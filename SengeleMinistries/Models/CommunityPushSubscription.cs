
using System;
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class CommunityPushSubscription
    {
        [Key]
        public int Id { get; set; }

        public int MemberId { get; set; }

        public CommunityProfile Profile { get; set; } = null!;

        // ==========================================
        // BROWSER PUSH SUBSCRIPTION
        // ==========================================

        [Required]
        [MaxLength(4096)]
        public string Endpoint { get; set; } = string.Empty;

        [Required]
        [MaxLength(64)]
        public string EndpointHash { get; set; } = string.Empty;

        [Required]
        [MaxLength(255)]
        public string P256dh { get; set; } = string.Empty;

        [Required]
        [MaxLength(128)]
        public string AuthSecret { get; set; } = string.Empty;

        // ==========================================
        // NOTIFICATION PREFERENCES
        // ==========================================

        [Required]
        [MaxLength(2)]
        public string Language { get; set; } = "en";

        public bool IsEnabled { get; set; } = true;

        // ==========================================
        // SUBSCRIPTION HISTORY
        // ==========================================

        public DateTime CreatedAtUtc { get; set; }
            = DateTime.UtcNow;

        public DateTime UpdatedAtUtc { get; set; }
            = DateTime.UtcNow;

        public DateTime? ExpiresAtUtc { get; set; }
    }
}
