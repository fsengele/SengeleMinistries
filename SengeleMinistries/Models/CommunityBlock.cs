using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace SengeleMinistries.Models
{
    [Index(
        nameof(BlockerMemberId),
        nameof(BlockedMemberId),
        IsUnique = true)]
    public class CommunityBlock
    {
        [Key]
        public int Id { get; set; }

        public int BlockerMemberId { get; set; }

        public int BlockedMemberId { get; set; }

        public DateTime CreatedAtUtc { get; set; }
            = DateTime.UtcNow;
    }
}