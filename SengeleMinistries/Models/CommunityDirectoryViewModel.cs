namespace SengeleMinistries.Models
{
    public class CommunityDirectoryViewModel
    {
        public string? Search { get; set; }

        public string? CountryCode { get; set; }

        public string? State { get; set; }

        public string? City { get; set; }

        public int Page { get; set; } = 1;

        public int PageSize { get; set; } = 12;

        public int TotalMembers { get; set; }

        public int TotalPages =>
            PageSize > 0
                ? Math.Max(1, (int)Math.Ceiling(
                    TotalMembers / (double)PageSize))
                : 1;

        public IReadOnlyList<CommunityMemberSummary> Members
        { get; set; } = Array.Empty<CommunityMemberSummary>();
    }


    // ==========================================
    // COMMUNITY PUBLIC PROFILE SUMMARY
    // ==========================================

    public class CommunityMemberSummary
    {
        public int MemberId { get; set; }

        public string DisplayName { get; set; } = string.Empty;

        public string? Bio { get; set; }

        public string? CountryCode { get; set; }

        public string? State { get; set; }

        public string? City { get; set; }

        public string? ProfileImageUrl { get; set; }

        public bool AllowFriendRequests { get; set; }

        public int? FriendshipId { get; set; }

        public string FriendshipState { get; set; } = "None";
    }
}