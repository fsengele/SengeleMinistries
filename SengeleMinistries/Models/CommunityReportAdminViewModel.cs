using System;
using System.Collections.Generic;

namespace SengeleMinistries.Models
{
    public class CommunityReportAdminViewModel
    {
        public string Status { get; set; } = "Pending";

        public int PendingCount { get; set; }

        public int UnderReviewCount { get; set; }

        public int ResolvedCount { get; set; }

        public int DismissedCount { get; set; }

        public int Page { get; set; } = 1;

        public int PageSize { get; set; } = 20;

        public int TotalReports { get; set; }

        public int TotalPages =>
            PageSize > 0
                ? (int)Math.Ceiling(
                    (double)TotalReports / PageSize)
                : 0;

        public IReadOnlyList<CommunityReportAdminItem> Reports
        { get; set; } = Array.Empty<CommunityReportAdminItem>();
    }

    public class CommunityReportAdminItem
    {
        public int Id { get; set; }

        public int ReporterMemberId { get; set; }

        public string ReporterName { get; set; } = string.Empty;

        public int ReportedMemberId { get; set; }

        public string ReportedName { get; set; } = string.Empty;

        public string Reason { get; set; } = string.Empty;

        public string? Description { get; set; }

        public string Status { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; }

        public int? ReviewedByMemberId { get; set; }

        public DateTime? ReviewedAtUtc { get; set; }

        public string? AdminNotes { get; set; }
    }
}