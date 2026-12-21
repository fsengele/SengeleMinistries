
using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class AIChatRequest
    {
        [Required]
        [StringLength(2000, MinimumLength = 1)]
        public string Message { get; set; } = string.Empty;
    }
}
