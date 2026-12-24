
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class InspirationMessage
    {
        public int Id { get; set; }

        [Required]
        [MaxLength(200)]
        public string Title { get; set; } = string.Empty;

        [Required]
        [MaxLength(2000)]
        public string Content { get; set; } = string.Empty;

        [Required]
        [MaxLength(100)]
        public string BibleReference { get; set; } = string.Empty;

        [MaxLength(1000)]
        public string BibleVerse { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Category { get; set; } = string.Empty;

        [Required]
        [MaxLength(50)]
        public string Context { get; set; } = "General";

        [Required]
        [MaxLength(5)]
        public string Language { get; set; } = "en";

        [MaxLength(1000)]
        public string? ImageUrl { get; set; }

        public bool IsAIGenerated { get; set; } = true;

        public bool IsApproved { get; set; } = false;

        public bool IsPublished { get; set; } = false;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? PublishedAt { get; set; }
    }
}
