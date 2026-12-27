using System.ComponentModel.DataAnnotations;

namespace SengeleMinistries.Models
{
    public class CommunityProfileViewModel
    {
        [Required]
        [StringLength(80, MinimumLength = 2)]
        [Display(Name = "Display name")]
        public string DisplayName { get; set; } = string.Empty;

        [MaxLength(1000)]
        [Display(Name = "About me")]
        public string? Bio { get; set; }

        [StringLength(2)]
        [RegularExpression("^[A-Za-z]{2}$")]
        [Display(Name = "Country")]
        public string? CountryCode { get; set; }

        [MaxLength(100)]
        [Display(Name = "State / Province")]
        public string? State { get; set; }

        [MaxLength(100)]
        [Display(Name = "City")]
        public string? City { get; set; }

        [Required]
        [RegularExpression("^(en|fr)$")]
        [Display(Name = "Preferred language")]
        public string PreferredLanguage { get; set; } = "en";

        [Display(Name = "Make my community profile discoverable")]
        public bool IsDiscoverable { get; set; } = false;

        [Display(Name = "Allow friend requests")]
        public bool AllowFriendRequests { get; set; } = false;
    }
}