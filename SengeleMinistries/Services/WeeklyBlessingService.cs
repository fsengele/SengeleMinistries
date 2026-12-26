using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace SengeleMinistries.Services
{
    public class WeeklyBlessingService
    {
        private readonly ApplicationDbContext _db;
        private readonly IEmailSender _emailSender;
        private readonly IConfiguration _configuration;
        private readonly ILogger<WeeklyBlessingService> _logger;

        public WeeklyBlessingService(
            ApplicationDbContext db,
            IEmailSender emailSender,
            IConfiguration configuration,
            ILogger<WeeklyBlessingService> logger)
        {
            _db = db;
            _emailSender = emailSender;
            _configuration = configuration;
            _logger = logger;
        }

        // ==========================================
        // WEEKLY BLESSING GENERATION AND DELIVERY
        // ==========================================

        public async Task SendWeekAsync(
            DateTime weekStart,
            CancellationToken cancellationToken = default)
        {
            if (!_configuration.GetValue<bool>(
                "WeeklyBlessing:Enabled"))
            {
                return;
            }

            weekStart = weekStart.Date;

            if (weekStart.DayOfWeek != DayOfWeek.Sunday)
            {
                throw new ArgumentException(
                    "The week must start on Sunday.",
                    nameof(weekStart));
            }

            string? baseUrl =
                _configuration["WeeklyBlessing:BaseUrl"];
            string? postalAddress =
    _configuration["WeeklyBlessing:PostalAddress"];

            if (string.IsNullOrWhiteSpace(postalAddress))
            {
                string[] addressParts =
                {
        _configuration["Shippo:Sender:Street1"] ?? "",
        _configuration["Shippo:Sender:City"] ?? "",
        _configuration["Shippo:Sender:State"] ?? "",
        _configuration["Shippo:Sender:Zip"] ?? "",
        _configuration["Shippo:Sender:Country"] ?? ""
    };

                if (addressParts.All(p => !string.IsNullOrWhiteSpace(p)))
                {
                    postalAddress = string.Join(", ",
                        addressParts.Select(p => p.Trim()));
                }
            }

            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var siteUri) ||
                siteUri.Scheme != Uri.UriSchemeHttps ||
                !string.IsNullOrEmpty(siteUri.UserInfo) ||
                !string.IsNullOrEmpty(siteUri.Query) ||
                !string.IsNullOrEmpty(siteUri.Fragment) ||
                siteUri.AbsolutePath != "/" ||
                string.IsNullOrWhiteSpace(postalAddress))
            {
                _logger.LogWarning(
                    "Weekly blessing configuration is incomplete.");

                return;
            }

            string site =
                siteUri.GetLeftPart(UriPartial.Authority);

            string[] languages = { "fr", "en" };

            foreach (string language in languages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                DateTime now = DateTime.UtcNow;

                var publishedMessages = _db.InspirationMessages
                    .AsNoTracking()
                    .Where(m =>
                        m.Language == language &&
                        m.Category == "Hope" &&
                        m.IsApproved &&
                        m.IsPublished &&
                        m.PublishedAt != null &&
                        m.PublishedAt <= now);

                int? existingMessageId =
                    await _db.WeeklyBlessingDeliveries
                        .AsNoTracking()
                        .Where(d =>
                            d.WeekStart == weekStart &&
                            d.Language == language)
                        .OrderBy(d => d.Id)
                        .Select(d => (int?)d.InspirationMessageId)
                        .FirstOrDefaultAsync(cancellationToken);

                var message = existingMessageId.HasValue
                    ? await publishedMessages.FirstOrDefaultAsync(
                        m => m.Id == existingMessageId.Value,
                        cancellationToken)
                    : await publishedMessages
                        .OrderByDescending(m =>
                            m.Context == "General" ||
                            m.Context == "Home")
                        .ThenByDescending(m => m.PublishedAt)
                        .ThenByDescending(m => m.Id)
                        .FirstOrDefaultAsync(cancellationToken);

                if (message == null)
                {
                    _logger.LogInformation(
                        "No weekly hope message available for {Language}.",
                        language);

                    continue;
                }

                var memberIds = await _db.Members
                    .AsNoTracking()
                    .Where(m =>
                        m.EmailConfirmed &&
                        m.WeeklyBlessingSubscribed &&
                        m.WeeklyBlessingSubscribedAtUtc != null &&
                        m.WeeklyBlessingLanguage == language &&
                        !_db.WeeklyBlessingDeliveries.Any(d =>
                            d.MemberId == m.Id &&
                            d.WeekStart == weekStart))
                    .OrderBy(m => m.Id)
                    .Select(m => m.Id)
                    .ToListAsync(cancellationToken);

                foreach (int memberId in memberIds)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    await SendToMemberAsync(
                        memberId,
                        weekStart,
                        message,
                        language,
                        site,
                        postalAddress,
                        cancellationToken);
                }
            }
        }

        // ==========================================
        // PERSONALIZED EMAIL DELIVERY
        // ==========================================

        private async Task SendToMemberAsync(
            int memberId,
            DateTime weekStart,
            InspirationMessage message,
            string language,
            string site,
            string postalAddress,
            CancellationToken cancellationToken)
        {
            var member = await _db.Members
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    m => m.Id == memberId,
                    cancellationToken);

            if (member == null ||
                !member.EmailConfirmed ||
                !member.WeeklyBlessingSubscribed ||
                member.WeeklyBlessingLanguage != language ||
                !member.WeeklyBlessingSubscribedAtUtc.HasValue ||
                string.IsNullOrWhiteSpace(member.Email))
            {
                return;
            }

            string token = Convert.ToHexString(
                RandomNumberGenerator.GetBytes(32));

            string tokenHash = Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(token)));

            var delivery = new WeeklyBlessingDelivery
            {
                MemberId = member.Id,
                InspirationMessageId = message.Id,
                WeekStart = weekStart,
                Language = language,
                Status = "Reserved",
                CreatedAtUtc = DateTime.UtcNow,
                SubscriptionStartedAtUtc =
                    member.WeeklyBlessingSubscribedAtUtc.Value,
                UnsubscribeTokenHash = tokenHash
            };

            string unsubscribeUrl =
                site + "/WeeklyBlessing/Unsubscribe?token=" +
                Uri.EscapeDataString(token);

            string subject = language == "fr"
                ? "Votre bénédiction de la semaine | Sengele Ministries"
                : "Your weekly blessing | Sengele Ministries";

            string html = BuildEmail(
                member,
                message,
                language,
                site,
                unsubscribeUrl,
                postalAddress);

            // Reserve delivery before sending.
            // Prevent duplicate weekly emails.

            _db.WeeklyBlessingDeliveries.Add(delivery);

            try
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                _db.Entry(delivery).State =
                    EntityState.Detached;

                bool alreadyReserved =
                    await _db.WeeklyBlessingDeliveries
                        .AsNoTracking()
                        .AnyAsync(d =>
                            d.MemberId == memberId &&
                            d.WeekStart == weekStart,
                            cancellationToken);

                if (alreadyReserved)
                {
                    return;
                }

                throw;
            }

            try
            {
                bool stillEligible = await _db.Members
                    .AsNoTracking()
                    .AnyAsync(m =>
                        m.Id == memberId &&
                        m.EmailConfirmed &&
                        m.Email == member.Email &&
                        m.WeeklyBlessingSubscribed &&
                        m.WeeklyBlessingLanguage == language &&
                        m.WeeklyBlessingSubscribedAtUtc ==
                            delivery.SubscriptionStartedAtUtc,
                        cancellationToken);

                bool stillPublished =
                    await _db.InspirationMessages
                        .AsNoTracking()
                        .AnyAsync(m =>
                            m.Id == message.Id &&
                            m.IsApproved &&
                            m.IsPublished &&
                            m.Language == language &&
                            m.Category == "Hope" &&
                            m.PublishedAt != null &&
                            m.PublishedAt <= DateTime.UtcNow,
                            cancellationToken);

                if (!stillEligible || !stillPublished)
                {
                    delivery.Status = "Skipped";

                    await _db.SaveChangesAsync(
                        CancellationToken.None);

                    return;
                }

                cancellationToken.ThrowIfCancellationRequested();

                await _emailSender.SendEmailAsync(
                    member.Email,
                    subject,
                    html);

                delivery.Status = "Sent";
                delivery.SentAtUtc = DateTime.UtcNow;

                await _db.SaveChangesAsync(
                    CancellationToken.None);

                _logger.LogInformation(
                    "Weekly blessing sent. Delivery ID: {Id}",
                    delivery.Id);
            }
            catch (Exception ex)
            {
                // Avoid automatically resending an email
                // when SMTP delivery status is uncertain.

                delivery.Status = "Uncertain";
                delivery.SentAtUtc = null;

                _logger.LogWarning(
                    "Weekly blessing delivery {Id} requires review. Error: {ErrorType}",
                    delivery.Id,
                    ex.GetType().Name);

                await _db.SaveChangesAsync(
                    CancellationToken.None);

                cancellationToken.ThrowIfCancellationRequested();
            }
            finally
            {
                _db.Entry(delivery).State =
                    EntityState.Detached;
            }
        }

        // ==========================================
        // PROFESSIONAL BILINGUAL EMAIL TEMPLATE
        // ==========================================

        private static string BuildEmail(
            Member member,
            InspirationMessage message,
            string language,
            string site,
            string unsubscribeUrl,
            string postalAddress)
        {
            bool isFrench = language == "fr";

            string T(string en, string fr) =>
                isFrench ? fr : en;

            string H(string? value) =>
                WebUtility.HtmlEncode(value ?? string.Empty);

            string content = H(message.Content)
                .Replace("\r\n", "\n")
                .Replace("\r", "\n")
                .Replace("\n", "<br>");

            string aiNote = message.IsAIGenerated
                ? T(
                    "AI-generated message approved for publication.",
                    "Message généré par l'IA et approuvé pour publication.")
                : string.Empty;

            return $"""
                <!DOCTYPE html>

                <html lang="{language}">

                <body style="
                    margin:0;
                    padding:20px 8px;
                    background:#F7F5EF;
                    color:#365544;
                    font-family:Arial,sans-serif;">

                    <table role="presentation"
                           width="100%"
                           cellspacing="0"
                           cellpadding="0">

                        <tr>
                            <td align="center">

                                <table role="presentation"
                                       width="100%"
                                       cellspacing="0"
                                       cellpadding="0"
                                       style="
                                       max-width:620px;
                                       background:#FFFFFF;
                                       border:1px solid #E4DFD0;">

                                    <tr>
                                        <td align="center"
                                            style="
                                            padding:30px;
                                            background:#365544;
                                            color:#FFFFFF;">

                                            <img
                                                src="{H(site)}/images/icons/icon-192.png"
                                                width="64"
                                                height="64"
                                                alt="Sengele Ministries"
                                                style="display:block;margin:0 auto 15px;">

                                            <strong style="letter-spacing:3px;">
                                                SENGELE MINISTRIES
                                            </strong>

                                            <h1 style="
                                                font-family:Georgia,serif;
                                                font-size:30px;
                                                color:#FFFFFF;">

                                                {T(
                                                    "Weekly Blessing",
                                                    "Bénédiction de la semaine")}

                                            </h1>

                                            <p style="color:#D4B77C;">

                                                {T(
                                                    "Prayer · Hope",
                                                    "Prière · Espérance")}

                                            </p>

                                        </td>
                                    </tr>

                                    <tr>
                                        <td>

                                            <img
                                                src="{H(site)}/images/inspiration/hope-03.jpg"
                                                width="620"
                                                alt="{T(
                                                    "After the storm",
                                                    "Après la tempête")}"
                                                style="
                                                display:block;
                                                width:100%;
                                                max-width:620px;
                                                height:auto;">

                                        </td>
                                    </tr>

                                    <tr>
                                        <td style="
                                            padding:30px 25px;
                                            line-height:1.8;">

                                            <p style="font-size:17px;">

                                                {T("Dear", "Bonjour")}
                                                {H(member.FirstName)},

                                            </p>

                                            <h2 style="
                                                font-family:Georgia,serif;
                                                font-size:27px;
                                                line-height:1.3;
                                                color:#365544;">

                                                {H(message.Title)}

                                            </h2>

                                            <p style="font-size:16px;">

                                                {content}

                                            </p>

                                            <div style="
                                                background:#F7F5EF;
                                                border-left:4px solid #D4B77C;
                                                padding:16px;
                                                margin:25px 0;">

                                                <strong>

                                                    {H(message.BibleReference)}

                                                </strong>

                                            </div>

                                            <p style="
                                                font-family:Georgia,serif;
                                                font-size:23px;
                                                font-style:italic;
                                                color:#365544;">

                                                {T(
                                                    "After the storm, there is life.",
                                                    "Après la tempête, il y a la vie.")}

                                            </p>

                                            <p>

                                                {T(
                                                    "May the Lord Jesus Christ strengthen your faith and renew your hope.",
                                                    "Que le Seigneur Jésus-Christ fortifie votre foi et renouvelle votre espérance.")}

                                            </p>

                                            <p>
                                                <strong>
                                                    Sengele Ministries
                                                </strong>
                                            </p>

                                            <p style="margin:30px 0;">

                                                <a href="{H(site)}/Inspiration"
                                                   style="
                                                   display:inline-block;
                                                   background:#365544;
                                                   color:#FFFFFF;
                                                   padding:14px 25px;
                                                   text-decoration:none;
                                                   border-radius:5px;">

                                                    {T(
                                                        "Visit the Sanctuary of Hope",
                                                        "Visiter le Sanctuaire de l'espérance")}

                                                </a>

                                            </p>

                                        </td>
                                    </tr>

                                    <tr>
                                        <td align="center"
                                            style="
                                            background:#F7F5EF;
                                            padding:25px;
                                            font-size:12px;
                                            line-height:1.7;
                                            color:#47564B;">

                                            <p>{aiNote}</p>

                                            <p>

                                                {T(
                                                    "You receive this email because you chose to receive weekly blessings.",
                                                    "Vous recevez cet email parce que vous avez choisi de recevoir les bénédictions hebdomadaires.")}

                                            </p>

                                            <p>Sengele Ministries</p>

                                            <p>{H(postalAddress)}</p>

                                            <a href="{H(unsubscribeUrl)}"
                                               style="color:#365544;">

                                                {T(
                                                    "Unsubscribe",
                                                    "Se désabonner")}

                                            </a>

                                        </td>
                                    </tr>

                                </table>

                            </td>
                        </tr>

                    </table>

                </body>

                </html>
                """;
        }
    }
}