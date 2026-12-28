using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Data;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Authorize]
    [Route("Community/Reports")]
    public class CommunityReportController : Controller
    {
        private readonly ApplicationDbContext _db;

        private static readonly string[] AllowedReasons =
        {
            "Harassment",
            "FakeProfile",
            "InappropriateBehavior",
            "Spam",
            "Scam",
            "Other"
        };

        public CommunityReportController(ApplicationDbContext db)
        {
            _db = db;
        }

        private static string T(string en, string fr)
        {
            return CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr"
                ? fr
                : en;
        }

        // ==========================================
        // SUBMIT COMMUNITY REPORT
        // ==========================================

        [HttpPost("Submit")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Submit(
            int targetMemberId,
            string? reason,
            string? description,
            CancellationToken cancellationToken)
        {
            // ==========================================
            // AUTHENTICATED MEMBER VALIDATION
            // ==========================================

            if (!int.TryParse(
                User.FindFirst("MemberId")?.Value,
                out int memberId))
            {
                return Forbid();
            }

            if (targetMemberId <= 0 ||
                targetMemberId == memberId)
            {
                return ReturnToMembers(T(
                    "Invalid member selection.",
                    "Sélection du membre invalide."));
            }

            // ==========================================
            // REPORT REASON VALIDATION
            // ==========================================

            string? selectedReason = AllowedReasons
                .FirstOrDefault(r => string.Equals(
                    r,
                    reason?.Trim(),
                    StringComparison.OrdinalIgnoreCase));

            if (selectedReason == null)
            {
                return ReturnToMembers(T(
                    "Please select a valid reason.",
                    "Veuillez sélectionner un motif valide."));
            }

            description = description?.Trim();

            if (description?.Length > 2000)
            {
                return ReturnToMembers(T(
                    "The description cannot exceed 2000 characters.",
                    "La description ne peut pas dépasser 2000 caractères."));
            }

            if (selectedReason == "Other" &&
                string.IsNullOrWhiteSpace(description))
            {
                return ReturnToMembers(T(
                    "Please describe the problem.",
                    "Veuillez décrire le problème."));
            }

            // ==========================================
            // SECURE REPORT CREATION
            // ==========================================

            var strategy = _db.Database
                .CreateExecutionStrategy();

            string result = await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();

                await using var transaction =
                    await _db.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable,
                        cancellationToken);

                bool reporterExists =
                    await _db.CommunityProfiles.AnyAsync(
                        p => p.MemberId == memberId &&
                             p.Member.EmailConfirmed,
                        cancellationToken);

                if (!reporterExists)
                {
                    return "Unauthorized";
                }

                // ==========================================
                // TARGET MEMBER VALIDATION
                // ==========================================

                bool targetExists =
                    await _db.CommunityProfiles.AnyAsync(
                        p => p.MemberId == targetMemberId &&
                             p.Member.EmailConfirmed,
                        cancellationToken);

                if (!targetExists)
                {
                    return "Unavailable";
                }

                bool targetDiscoverable =
                    await _db.CommunityProfiles.AnyAsync(
                        p => p.MemberId == targetMemberId &&
                             p.IsDiscoverable,
                        cancellationToken);

                bool existingFriendship =
                    await _db.CommunityFriendships.AnyAsync(
                        f =>
                            (
                                (f.MemberOneId == memberId &&
                                 f.MemberTwoId == targetMemberId)
                                ||
                                (f.MemberOneId == targetMemberId &&
                                 f.MemberTwoId == memberId)
                            )
                            &&
                            (f.Status == "Pending" ||
                             f.Status == "Accepted"),
                        cancellationToken);

                bool blockedByReporter =
                    await _db.CommunityBlocks.AnyAsync(
                        b => b.BlockerMemberId == memberId &&
                             b.BlockedMemberId == targetMemberId,
                        cancellationToken);

                bool blockedByTarget =
                    await _db.CommunityBlocks.AnyAsync(
                        b => b.BlockerMemberId == targetMemberId &&
                             b.BlockedMemberId == memberId,
                        cancellationToken);

                if (!existingFriendship &&
                    !blockedByReporter &&
                    (!targetDiscoverable || blockedByTarget))
                {
                    return "Unavailable";
                }

                // ==========================================
                // PREVENT DUPLICATE ACTIVE REPORTS
                // ==========================================

                bool existingReport =
                    await _db.CommunityReports.AnyAsync(
                        r => r.ReporterMemberId == memberId &&
                             r.ReportedMemberId == targetMemberId &&
                             (r.Status == "Pending" ||
                              r.Status == "UnderReview"),
                        cancellationToken);

                if (existingReport)
                {
                    return "Duplicate";
                }

                // ==========================================
                // PREVENT REPORT ABUSE
                // ==========================================

                DateTime now = DateTime.UtcNow;

                DateTime since = now.AddHours(-24);

                int recentReports =
                    await _db.CommunityReports.CountAsync(
                        r => r.ReporterMemberId == memberId &&
                             r.CreatedAtUtc >= since,
                        cancellationToken);

                if (recentReports >= 5)
                {
                    return "LimitReached";
                }

                // ==========================================
                // SAVE REPORT
                // ==========================================

                var report = new CommunityReport
                {
                    ReporterMemberId = memberId,

                    ReportedMemberId = targetMemberId,

                    Reason = selectedReason,

                    Description =
                        string.IsNullOrWhiteSpace(description)
                            ? null
                            : description,

                    Status = "Pending",

                    CreatedAtUtc = now
                };

                _db.CommunityReports.Add(report);

                await _db.SaveChangesAsync(cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                return "Success";
            });

            // ==========================================
            // MEMBER RESPONSE
            // ==========================================

            if (result == "Unauthorized")
            {
                return Forbid();
            }

            string message = result switch
            {
                "Success" => T(
                    "Your report has been submitted confidentially to our moderation team.",
                    "Votre signalement a été transmis confidentiellement à notre équipe de modération."),

                "Duplicate" => T(
                    "You already have an active report concerning this member.",
                    "Vous avez déjà un signalement en cours concernant ce membre."),

                "LimitReached" => T(
                    "You have reached the report limit. Please try again later.",
                    "Vous avez atteint la limite de signalements. Veuillez réessayer plus tard."),

                _ => T(
                    "This member is unavailable.",
                    "Ce membre est indisponible.")
            };

            return ReturnToMembers(message);
        }

        // ==========================================
        // RETURN TO COMMUNITY DIRECTORY
        // ==========================================

        private IActionResult ReturnToMembers(string message)
        {
            TempData["ReportMessage"] = message;

            return RedirectToAction(
                "Members",
                "Community");
        }
    }
}