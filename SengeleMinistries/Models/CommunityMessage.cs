using System;
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class CommunityMessage
    {
        [Key]
        public int Id { get; set; }

        // ==========================================
        // CONVERSATION RELATIONSHIP
        // ==========================================

        public int ConversationId { get; set; }

        public CommunityConversation Conversation
        { get; set; } = null!;

        // ==========================================
        // MESSAGE SENDER
        // ==========================================

        public int SenderMemberId { get; set; }

        // ==========================================
        // MESSAGE CONTENT
        // ==========================================

        [Required]
        [MaxLength(4000)]
        public string Content { get; set; } = string.Empty;

        // ==========================================
        // MESSAGE DELIVERY AND READ STATUS
        // ==========================================

        public DateTime CreatedAtUtc { get; set; }
            = DateTime.UtcNow;

        public DateTime? ReadAtUtc { get; set; }
    }
}