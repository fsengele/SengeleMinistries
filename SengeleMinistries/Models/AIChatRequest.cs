
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class AIChatRequest
    {
        [Required]
        [StringLength(2000, MinimumLength = 1)]
        public string Message { get; set; } = string.Empty;

        [MaxLength(10)]
        public List<AIChatMessage> History { get; set; } = new();
    }

    public class AIChatMessage
    {
        [Required]
        [RegularExpression("^(user|model)$")]
        public string Role { get; set; } = string.Empty;

        [Required]
        [StringLength(8000, MinimumLength = 1)]
        public string Content { get; set; } = string.Empty;
    }
}
