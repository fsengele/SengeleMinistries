namespace SengeleMinistries.Models
{
    public class CommunityFriendsViewModel
    {
        public string Tab { get; set; } = "friends";

        public int Page { get; set; } = 1;

        public int TotalPages { get; set; } = 1;

        public int TotalMembers { get; set; }

        public IReadOnlyList<CommunityFriendListItem> Members
        { get; set; } = Array.Empty<CommunityFriendListItem>();
    }

    public class CommunityFriendListItem
    {
        public int FriendshipId { get; set; }

        public int MemberId { get; set; }

        public string DisplayName { get; set; } = string.Empty;

        public DateTime CreatedAtUtc { get; set; }

        public string Status { get; set; } = string.Empty;
    }
}