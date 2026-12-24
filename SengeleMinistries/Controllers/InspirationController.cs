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

        private static string GetLanguage()
        {
            return CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr"
                ? "fr"
                : "en";
        }

        // ==========================================
        // DEDICATED INSPIRATION PAGE
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
            string? category,
            CancellationToken cancellationToken)
        {
            string language = GetLanguage();

            var query = _db.InspirationMessages
                .AsNoTracking()
                .Where(m =>
                    m.Language == language &&
                    m.IsApproved &&
                    m.IsPublished &&
                    m.PublishedAt != null &&
                    m.PublishedAt <= DateTime.UtcNow);

            if (string.Equals(category, "Prayer",
                StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(m => m.Category == "Prayer");
            }
            else if (string.Equals(category, "Hope",
                StringComparison.OrdinalIgnoreCase))
            {
                query = query.Where(m => m.Category == "Hope");
            }

            var messages = await query
                .OrderByDescending(m => m.PublishedAt)
                .ThenByDescending(m => m.Id)
                .Take(60)
                .ToListAsync(cancellationToken);

            return View(messages);
        }

        // ==========================================
        // CONTEXTUAL INSPIRATION MESSAGES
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