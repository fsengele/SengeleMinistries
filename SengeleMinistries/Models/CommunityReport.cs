using System;
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class CommunityReport
    {
        [Key]
        public int Id { get; set; }

        // ==========================================
        // MEMBERS INVOLVED
        // ==========================================

        public int ReporterMemberId { get; set; }

        public int ReportedMemberId { get; set; }

        // ==========================================
        // REPORT INFORMATION
        // ==========================================

        [Required]
        [MaxLength(50)]
        public string Reason { get; set; } = string.Empty;

        [MaxLength(2000)]
        public string? Description { get; set; }

        // ==========================================
        // MODERATION STATUS
        // ==========================================

        [Required]
        [MaxLength(20)]
        public string Status { get; set; } = "Pending";

        public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

        // ==========================================
        // ADMINISTRATIVE REVIEW
        // ==========================================

        public int? ReviewedByMemberId { get; set; }

        public DateTime? ReviewedAtUtc { get; set; }

        [MaxLength(2000)]
        public string? AdminNotes { get; set; }
    }
}
