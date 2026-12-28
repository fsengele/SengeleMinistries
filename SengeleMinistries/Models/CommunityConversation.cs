using System;
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class CommunityConversation
    {
        [Key]
        public int Id { get; set; }

        // ==========================================
        // CONVERSATION PARTICIPANTS
        // ==========================================

        public int MemberOneId { get; set; }

        public int MemberTwoId { get; set; }

        // ==========================================
        // CONVERSATION HISTORY
        // ==========================================

        public DateTime CreatedAtUtc { get; set; }
            = DateTime.UtcNow;

        public DateTime? LastMessageAtUtc { get; set; }
    }
}