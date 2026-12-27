using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace SengeleMinistries.Models
{
    [Index(
        nameof(MemberOneId),
        nameof(MemberTwoId),
        IsUnique = true)]
    public class CommunityFriendship
    {
        [Key]
        public int Id { get; set; }

        public int MemberOneId { get; set; }

        public int MemberTwoId { get; set; }

        public int RequestedByMemberId { get; set; }

        [Required]
        [MaxLength(20)]
        public string Status { get; set; } = "Pending";

        public DateTime CreatedAtUtc { get; set; }
            = DateTime.UtcNow;

        public DateTime? RespondedAtUtc { get; set; }

        public DateTime? UpdatedAtUtc { get; set; }
    }
}