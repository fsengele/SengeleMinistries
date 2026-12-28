using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Authorize(Policy = "AdminOnly")]
    [Route("Admin/CommunityModeration")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public class CommunityModerationController : Controller
    {
        private readonly ApplicationDbContext _db;

        private static readonly string[] AllowedStatuses =
        {
            "Pending",
            "UnderReview",
            "Resolved",
            "Dismissed"
        };

        public CommunityModerationController(
            ApplicationDbContext db)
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
        // ADMIN SECURITY VALIDATION
        // ==========================================

        private async Task<int?> GetAdminIdAsync(
            CancellationToken cancellationToken)
        {
            if (!int.TryParse(
                User.FindFirst("MemberId")?.Value,
                out int memberId))
            {
                return null;
            }

            bool isAdmin = await _db.Members
                .AsNoTracking()
                .AnyAsync(
                    m => m.Id == memberId &&
                         m.IsAdmin &&
                         m.EmailConfirmed,
                    cancellationToken);

            return isAdmin ? memberId : null;
        }

        // ==========================================
        // STATUS FILTER
        // ==========================================

        private static string GetStatus(string? status)
        {
            if (string.Equals(
                status,
                "All",
                StringComparison.OrdinalIgnoreCase))
            {
                return "All";
            }

            return AllowedStatuses.FirstOrDefault(
                s => string.Equals(
                    s,
                    status,
                    StringComparison.OrdinalIgnoreCase))
                ?? "Pending";
        }

        // ==========================================
        // ADMIN MODERATION DASHBOARD
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
            string? status,
            int page = 1,
            CancellationToken cancellationToken = default)
        {
            int? adminId = await GetAdminIdAsync(
                cancellationToken);

            if (!adminId.HasValue)
            {
                return Forbid();
            }

            string selectedStatus = GetStatus(status);

            const int pageSize = 20;

            var counts = await _db.CommunityReports
                .AsNoTracking()
                .GroupBy(r => r.Status)
                .Select(g => new
                {
                    Status = g.Key,
                    Count = g.Count()
                })
                .ToDictionaryAsync(
                    x => x.Status,
                    x => x.Count,
                    cancellationToken);

            var query = _db.CommunityReports
                .AsNoTracking();

            if (selectedStatus != "All")
            {
                query = query.Where(
                    r => r.Status == selectedStatus);
            }

            int totalReports = await query.CountAsync(
                cancellationToken);

            int totalPages = Math.Max(
                1,
                (int)Math.Ceiling(
                    (double)totalReports / pageSize));

            page = Math.Clamp(page, 1, totalPages);

            // ==========================================
            // LOAD REPORTS AND COMMUNITY MEMBERS
            // ==========================================

            var reportsQuery =
                from report in query
                join reporter in _db.CommunityProfiles
                    on report.ReporterMemberId
                    equals reporter.MemberId
                join reported in _db.CommunityProfiles
                    on report.ReportedMemberId
                    equals reported.MemberId
                select new CommunityReportAdminItem
                {
                    Id = report.Id,

                    ReporterMemberId =
                        report.ReporterMemberId,

                    ReporterName =
                        reporter.DisplayName,

                    ReportedMemberId =
                        report.ReportedMemberId,

                    ReportedName =
                        reported.DisplayName,

                    Reason = report.Reason,

                    Description = report.Description,

                    Status = report.Status,

                    CreatedAtUtc = report.CreatedAtUtc,

                    ReviewedByMemberId =
                        report.ReviewedByMemberId,

                    ReviewedAtUtc =
                        report.ReviewedAtUtc,

                    AdminNotes = report.AdminNotes
                };

            var reports = await reportsQuery
                .OrderByDescending(r => r.CreatedAtUtc)
                .ThenByDescending(r => r.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            var model = new CommunityReportAdminViewModel
            {
                Status = selectedStatus,

                PendingCount =
                    counts.GetValueOrDefault("Pending"),

                UnderReviewCount =
                    counts.GetValueOrDefault("UnderReview"),

                ResolvedCount =
                    counts.GetValueOrDefault("Resolved"),

                DismissedCount =
                    counts.GetValueOrDefault("Dismissed"),

                Page = page,

                PageSize = pageSize,

                TotalReports = totalReports,

                Reports = reports
            };

            return View(model);
        }

        // ==========================================
        // REVIEW AND UPDATE REPORT STATUS
        // ==========================================

        [HttpPost("Review")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Review(
            int reportId,
            string? newStatus,
            string? adminNotes,
            string? returnStatus,
            CancellationToken cancellationToken)
        {
            int? adminId = await GetAdminIdAsync(
                cancellationToken);

            if (!adminId.HasValue)
            {
                return Forbid();
            }

            string filter = GetStatus(returnStatus);

            string? selectedStatus = AllowedStatuses
                .FirstOrDefault(s => string.Equals(
                    s,
                    newStatus,
                    StringComparison.OrdinalIgnoreCase));

            if (reportId <= 0 ||
                selectedStatus == null ||
                selectedStatus == "Pending")
            {
                TempData["ModerationMessage"] = T(
                    "Invalid moderation action.",
                    "Action de modération invalide.");

                return RedirectToAction(
                    nameof(Index),
                    new { status = filter });
            }

            adminNotes = adminNotes?.Trim();

            if (adminNotes?.Length > 2000)
            {
                TempData["ModerationMessage"] = T(
                    "Administrator notes cannot exceed 2000 characters.",
                    "Les notes administratives ne peuvent pas dépasser 2000 caractères.");

                return RedirectToAction(
                    nameof(Index),
                    new { status = filter });
            }

            // Require a written explanation when closing a report.

            if ((selectedStatus == "Resolved" ||
                 selectedStatus == "Dismissed") &&
                string.IsNullOrWhiteSpace(adminNotes))
            {
                TempData["ModerationMessage"] = T(
                    "Please explain your moderation decision.",
                    "Veuillez expliquer votre décision de modération.");

                return RedirectToAction(
                    nameof(Index),
                    new { status = filter });
            }

            // ==========================================
            // VALID STATUS TRANSITIONS
            // ==========================================

            string expectedStatus =
                selectedStatus == "UnderReview"
                    ? "Pending"
                    : "UnderReview";

            DateTime now = DateTime.UtcNow;

            int updated = await _db.CommunityReports
                .Where(r =>
                    r.Id == reportId &&
                    r.Status == expectedStatus)
                .ExecuteUpdateAsync(
                    setters => setters

                        .SetProperty(
                            r => r.Status,
                            selectedStatus)

                        .SetProperty(
                            r => r.ReviewedByMemberId,
                            adminId)

                        .SetProperty(
                            r => r.ReviewedAtUtc,
                            (DateTime?)now)

                        .SetProperty(
                            r => r.AdminNotes,
                            adminNotes),

                    cancellationToken);

            TempData["ModerationMessage"] =
                updated == 1
                    ? T(
                        "The report has been updated successfully.",
                        "Le signalement a été mis à jour avec succès.")
                    : T(
                        "This report is unavailable or has already been updated.",
                        "Ce signalement est indisponible ou a déjà été mis à jour.");

            return RedirectToAction(
                nameof(Index),
                new { status = filter });
        }
    }
}