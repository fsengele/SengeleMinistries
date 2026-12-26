using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.EntityFrameworkCore;

namespace SengeleMinistries.Models
{
    [Index(
        nameof(MemberId),
        nameof(WeekStart),
        IsUnique = true)]

    [Index(
        nameof(UnsubscribeTokenHash),
        IsUnique = true)]

    public class WeeklyBlessingDelivery
    {
        [Key]
        public int Id { get; set; }

        public int MemberId { get; set; }

        public int InspirationMessageId { get; set; }

        [Column(TypeName = "date")]
        public DateTime WeekStart { get; set; }

        [Required]
        [MaxLength(5)]
        public string Language { get; set; } = "en";

        [Required]
        [MaxLength(20)]
        public string Status { get; set; } = "Reserved";

        public DateTime CreatedAtUtc { get; set; }
            = DateTime.UtcNow;

        public DateTime? SentAtUtc { get; set; }

        public DateTime SubscriptionStartedAtUtc { get; set; }

        [Required]
        [MaxLength(64)]
        public string UnsubscribeTokenHash { get; set; }
            = string.Empty;
    }
}