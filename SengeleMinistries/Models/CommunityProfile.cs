using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SengeleMinistries.Models
{
    public class CommunityProfile
    {
        [Key]
        public int MemberId { get; set; }

        [ForeignKey(nameof(MemberId))]
        public Member Member { get; set; } = null!;

        [Required]
        [StringLength(80, MinimumLength = 2)]
        public string DisplayName { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string? Bio { get; set; }

        [MaxLength(2)]
        public string? CountryCode { get; set; }

        [MaxLength(100)]
        public string? State { get; set; }

        [MaxLength(100)]
        public string? City { get; set; }

        [MaxLength(5)]
        public string PreferredLanguage { get; set; } = "en";

        [MaxLength(1000)]
        public string? ProfileImageUrl { get; set; }

        public bool IsDiscoverable { get; set; } = false;

        public bool AllowFriendRequests { get; set; } = false;

        public DateTime JoinedAtUtc { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAtUtc { get; set; }
    }
}
