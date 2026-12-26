using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Route("Inspiration")]
    public class InspirationController : Controller
    {
        private readonly ApplicationDbContext _db;

        private static readonly string[] AllowedContexts =
        {
            "General",
            "Home",
            "About",
            "Events",
            "Messages",
            "Contact",
            "Donate"
        };

        public InspirationController(ApplicationDbContext db)
        {
            _db = db;
        }

        // ==========================================
        // CURRENT LANGUAGE
        // ==========================================

        private static string GetLanguage()
        {
            return CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr"
                ? "fr"
                : "en";
        }

        // ==========================================
        // SEATTLE TIME ZONE
        // ==========================================

        private static TimeZoneInfo GetSeattleTimeZone()
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(
                "America/Los_Angeles",
                out var timeZone))
            {
                return timeZone;
            }

            return TimeZoneInfo.FindSystemTimeZoneById(
                "Pacific Standard Time");
        }

        // ==========================================
        // DAILY SPIRITUAL INSPIRATION PAGE
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
            string? category,
            CancellationToken cancellationToken)
        {
            string language = GetLanguage();

            DateTime now = DateTime.UtcNow;

            TimeZoneInfo seattleTimeZone =
                GetSeattleTimeZone();

            DateTime today =
                TimeZoneInfo.ConvertTimeFromUtc(
                    now,
                    seattleTimeZone).Date;

            DateTime startUtc =
                TimeZoneInfo.ConvertTimeToUtc(
                    DateTime.SpecifyKind(
                        today,
                        DateTimeKind.Unspecified),
                    seattleTimeZone);

            DateTime endUtc =
                TimeZoneInfo.ConvertTimeToUtc(
                    DateTime.SpecifyKind(
                        today.AddDays(1),
                        DateTimeKind.Unspecified),
                    seattleTimeZone);

            var query = _db.InspirationMessages
                .AsNoTracking()
                .Where(m =>
                    m.Language == language &&
                    m.IsApproved &&
                    m.IsPublished &&
                    m.PublishedAt != null &&
                    m.PublishedAt <= now);

            // ==========================================
            // CHECK TODAY'S BLESSINGS
            // ==========================================

            bool hasTodayMessages = await query
                .AnyAsync(m =>
                    m.PublishedAt >= startUtc &&
                    m.PublishedAt < endUtc,
                    cancellationToken);

            // Keep yesterday's messages temporarily
            // until today's first message is available.

            if (!hasTodayMessages)
            {
                endUtc = startUtc;

                startUtc =
                    TimeZoneInfo.ConvertTimeToUtc(
                        DateTime.SpecifyKind(
                            today.AddDays(-1),
                            DateTimeKind.Unspecified),
                        seattleTimeZone);
            }

            query = query.Where(m =>
                m.PublishedAt >= startUtc &&
                m.PublishedAt < endUtc);

            // ==========================================
            // PRAYER AND HOPE FILTERS
            // ==========================================

            if (string.Equals(
                category,
                "Prayer",
                StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(
                    m => m.Category == "Prayer");
            }
            else if (string.Equals(
                category,
                "Hope",
                StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(
                    m => m.Category == "Hope");
            }

            // ==========================================
            // DISPLAY DAILY BLESSINGS
            // ==========================================

            var messages = await query
                .OrderByDescending(m => m.PublishedAt)
                .ThenByDescending(m => m.Id)
                .Take(12)
                .ToListAsync(cancellationToken);

            ViewData["InspirationDate"] =
                hasTodayMessages
                    ? today
                    : today.AddDays(-1);

            ViewData["IsToday"] = hasTodayMessages;

            return View(messages);
        }

        // ==========================================
        // CONTEXTUAL INSPIRATION MESSAGES
        // HOME, ABOUT, MESSAGES, DONATE, ETC.
        // ==========================================

        [HttpGet("Latest")]
        public async Task<IActionResult> Latest(
            string context = "General",
            CancellationToken cancellationToken = default)
        {
            string language = GetLanguage();

            string selectedContext = AllowedContexts
                .FirstOrDefault(c => string.Equals(
                    c,
                    context,
                    StringComparison.OrdinalIgnoreCase))
                ?? "General";

            var query = _db.InspirationMessages
                .AsNoTracking()
                .Where(m =>
                    m.Language == language &&
                    m.IsApproved &&
                    m.IsPublished &&
                    m.PublishedAt != null &&
                    m.PublishedAt <= DateTime.UtcNow);

            var messages = await query
                .Where(m =>
                    m.Context == selectedContext ||
                    m.Context == "General")
                .OrderByDescending(m =>
                    m.Context == selectedContext)
                .ThenByDescending(m => m.PublishedAt)
                .ThenByDescending(m => m.Id)
                .Take(10)
                .Select(m => new
                {
                    id = m.Id,
                    title = m.Title,
                    content = m.Content,
                    bibleReference = m.BibleReference,
                    category = m.Category,
                    context = m.Context,
                    language = m.Language,
                    isAIGenerated = m.IsAIGenerated,
                    publishedAt = m.PublishedAt
                })
                .ToListAsync(cancellationToken);

            return Json(new
            {
                success = true,
                language,
                context = selectedContext,
                messages
            });
        }
    }
}