using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SengeleMinistries.Controllers
{
    [AllowAnonymous]
    [Route("WeeklyBlessing")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public class WeeklyBlessingController : Controller
    {
        private readonly ApplicationDbContext _db;

        public WeeklyBlessingController(
            ApplicationDbContext db)
        {
            _db = db;
        }

        // ==========================================
        // UNSUBSCRIBE CONFIRMATION - GET
        // ==========================================

        [HttpGet("Unsubscribe")]
        public async Task<IActionResult> Unsubscribe(
            string? token,
            CancellationToken cancellationToken)
        {
            Response.Headers["Referrer-Policy"] =
                "no-referrer";

            SetDefaultLanguage();

            string? tokenHash = HashToken(token);

            if (tokenHash == null)
            {
                ViewData["Status"] = "Invalid";

                return View("Unsubscribe", string.Empty);
            }

            var delivery = await _db.WeeklyBlessingDeliveries
                .AsNoTracking()
                .FirstOrDefaultAsync(d =>
                    d.UnsubscribeTokenHash == tokenHash,
                    cancellationToken);

            if (delivery == null)
            {
                ViewData["Status"] = "Invalid";

                return View("Unsubscribe", string.Empty);
            }

            ViewData["Language"] = delivery.Language;

            bool isSubscribed = await _db.Members
                .AsNoTracking()
                .AnyAsync(m =>
                    m.Id == delivery.MemberId &&
                    m.WeeklyBlessingSubscribed &&
                    m.WeeklyBlessingSubscribedAtUtc ==
                        delivery.SubscriptionStartedAtUtc,
                    cancellationToken);

            if (!isSubscribed)
            {
                ViewData["Status"] = "Inactive";

                return View("Unsubscribe", string.Empty);
            }

            ViewData["Status"] = "Confirm";

            return View("Unsubscribe", token);
        }

        // ==========================================
        // CONFIRM UNSUBSCRIPTION - POST
        // ==========================================

        [HttpPost("Unsubscribe")]
        [ActionName("Unsubscribe")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ConfirmUnsubscribe(
            [FromForm] string? token,
            CancellationToken cancellationToken)
        {
            Response.Headers["Referrer-Policy"] =
                "no-referrer";

            SetDefaultLanguage();

            string? tokenHash = HashToken(token);

            if (tokenHash == null)
            {
                ViewData["Status"] = "Invalid";

                return View("Unsubscribe", string.Empty);
            }

            var delivery = await _db.WeeklyBlessingDeliveries
                .AsNoTracking()
                .FirstOrDefaultAsync(d =>
                    d.UnsubscribeTokenHash == tokenHash,
                    cancellationToken);

            if (delivery == null)
            {
                ViewData["Status"] = "Invalid";

                return View("Unsubscribe", string.Empty);
            }

            ViewData["Language"] = delivery.Language;

            int updated = await _db.Members
                .Where(m =>
                    m.Id == delivery.MemberId &&
                    m.WeeklyBlessingSubscribed &&
                    m.WeeklyBlessingSubscribedAtUtc ==
                        delivery.SubscriptionStartedAtUtc)
                .ExecuteUpdateAsync(setters => setters

                    .SetProperty(
                        m => m.WeeklyBlessingSubscribed,
                        false)

                    .SetProperty(
                        m => m.WeeklyBlessingSubscribedAtUtc,
                        (DateTime?)null)

                    .SetProperty(
                        m => m.WeeklyBlessingUnsubscribeTokenHash,
                        (string?)null),

                    cancellationToken);

            ViewData["Status"] = updated > 0
                ? "Success"
                : "Inactive";

            return View("Unsubscribe", string.Empty);
        }

        // ==========================================
        // SECURE UNSUBSCRIBE TOKEN
        // ==========================================

        private static string? HashToken(string? token)
        {
            if (string.IsNullOrWhiteSpace(token) ||
                token.Length != 64 ||
                !token.All(Uri.IsHexDigit))
            {
                return null;
            }

            return Convert.ToHexString(
                SHA256.HashData(
                    Encoding.UTF8.GetBytes(token)));
        }

        // ==========================================
        // LANGUAGE
        // ==========================================

        private void SetDefaultLanguage()
        {
            ViewData["Language"] =
                CultureInfo.CurrentUICulture
                    .TwoLetterISOLanguageName == "fr"
                    ? "fr"
                    : "en";
        }
    }
}