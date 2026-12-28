using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Data;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Authorize]
    [Route("Community/Friends")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public class CommunityFriendshipController : Controller
    {
        private readonly ApplicationDbContext _db;

        public CommunityFriendshipController(
            ApplicationDbContext db)
        {
            _db = db;
        }

        private bool IsFrench =>
            CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr";

        private string T(string en, string fr)
        {
            return IsFrench ? fr : en;
        }

        // ==========================================
        // CURRENT VERIFIED COMMUNITY MEMBER
        // ==========================================

        private async Task<int?> GetMemberIdAsync(
            CancellationToken cancellationToken)
        {
            string? claim =
                User.FindFirst("MemberId")?.Value;

            if (!int.TryParse(claim, out int memberId) ||
                memberId <= 0)
            {
                return null;
            }

            bool isVerified =
                await _db.CommunityProfiles.AnyAsync(
                    p => p.MemberId == memberId &&
                         p.Member.EmailConfirmed,
                    cancellationToken);

            return isVerified ? memberId : null;
        }

        // ==========================================
        // SAFE RETURN NAVIGATION
        // ==========================================

        private IActionResult ReturnToMembers(string message)
        {
            TempData["FriendshipMessage"] = message;

            string? returnTab =
                Request.Query["returnTab"].FirstOrDefault();

            if (returnTab is "friends" or "received" or "sent")
            {
                return RedirectToAction(
                    nameof(Index),
                    new { tab = returnTab });
            }

            return RedirectToAction(
                "Members",
                "Community");
        }

        // ==========================================
        // MY FRIENDS AND FRIEND REQUESTS
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
            string tab = "friends",
            int page = 1,
            CancellationToken cancellationToken = default)
        {
            int? currentMemberId =
                await GetMemberIdAsync(cancellationToken);

            if (!currentMemberId.HasValue)
            {
                return Forbid();
            }

            int memberId = currentMemberId.Value;

            tab = tab?.ToLowerInvariant() switch
            {
                "received" => "received",
                "sent" => "sent",
                _ => "friends"
            };

            var friendships = _db.CommunityFriendships
                .AsNoTracking()
                .Where(f =>
                    f.MemberOneId == memberId ||
                    f.MemberTwoId == memberId);

            if (tab == "received")
            {
                friendships = friendships.Where(f =>
                    f.Status == "Pending" &&
                    f.RequestedByMemberId != memberId);
            }
            else if (tab == "sent")
            {
                friendships = friendships.Where(f =>
                    f.Status == "Pending" &&
                    f.RequestedByMemberId == memberId);
            }
            else
            {
                friendships = friendships.Where(f =>
                    f.Status == "Accepted");
            }

            // Exclude blocked members in both directions.

            var query =
                from friendship in friendships

                join profile in _db.CommunityProfiles.AsNoTracking()

                    on (friendship.MemberOneId == memberId
                        ? friendship.MemberTwoId
                        : friendship.MemberOneId)

                    equals profile.MemberId

                where profile.Member.EmailConfirmed &&

                    !_db.CommunityBlocks.Any(b =>
                        (b.BlockerMemberId == memberId &&
                         b.BlockedMemberId == profile.MemberId) ||
                        (b.BlockerMemberId == profile.MemberId &&
                         b.BlockedMemberId == memberId))

                select new CommunityFriendListItem
                {
                    FriendshipId = friendship.Id,
                    MemberId = profile.MemberId,
                    DisplayName = profile.DisplayName,
                    CreatedAtUtc = friendship.CreatedAtUtc,
                    Status = friendship.Status
                };

            const int pageSize = 12;

            int totalMembers = await query.CountAsync(
                cancellationToken);

            int totalPages = Math.Max(
                1,
                (int)Math.Ceiling(
                    totalMembers / (double)pageSize));

            page = Math.Clamp(page, 1, totalPages);

            var members = await query
                .OrderByDescending(m => m.CreatedAtUtc)
                .ThenByDescending(m => m.FriendshipId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            var model = new CommunityFriendsViewModel
            {
                Tab = tab,
                Page = page,
                TotalPages = totalPages,
                TotalMembers = totalMembers,
                Members = members
            };

            return View(model);
        }

        // ==========================================
        // SEND FRIEND REQUEST
        // ==========================================

        [HttpPost("Send")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Send(
            int targetMemberId,
            CancellationToken cancellationToken)
        {
            int? currentMemberId =
                await GetMemberIdAsync(cancellationToken);

            if (!currentMemberId.HasValue)
            {
                return Forbid();
            }

            int memberId = currentMemberId.Value;

            if (targetMemberId <= 0 ||
                targetMemberId == memberId)
            {
                return BadRequest();
            }

            int memberOneId =
                Math.Min(memberId, targetMemberId);

            int memberTwoId =
                Math.Max(memberId, targetMemberId);

            var strategy =
                _db.Database.CreateExecutionStrategy();

            string result = await strategy.ExecuteAsync(
                async () =>
                {
                    await using var transaction =
                        await _db.Database.BeginTransactionAsync(
                            IsolationLevel.Serializable,
                            cancellationToken);

                    bool senderIsDiscoverable =
                        await _db.CommunityProfiles.AnyAsync(
                            p => p.MemberId == memberId &&
                                 p.Member.EmailConfirmed &&
                                 p.IsDiscoverable,
                            cancellationToken);

                    if (!senderIsDiscoverable)
                    {
                        return "Private";
                    }

                    // Check blocking in both directions.

                    bool isBlocked =
                        await _db.CommunityBlocks.AnyAsync(
                            b =>
                                (b.BlockerMemberId == memberId &&
                                 b.BlockedMemberId == targetMemberId) ||

                                (b.BlockerMemberId == targetMemberId &&
                                 b.BlockedMemberId == memberId),

                            cancellationToken);

                    if (isBlocked)
                    {
                        return "Unavailable";
                    }

                    bool targetAvailable =
                        await _db.CommunityProfiles.AnyAsync(
                            p => p.MemberId == targetMemberId &&
                                 p.Member.EmailConfirmed &&
                                 p.IsDiscoverable &&
                                 p.AllowFriendRequests,
                            cancellationToken);

                    if (!targetAvailable)
                    {
                        return "Unavailable";
                    }

                    bool existingRelationship =
                        await _db.CommunityFriendships.AnyAsync(
                            f =>
                                f.MemberOneId == memberOneId &&
                                f.MemberTwoId == memberTwoId,
                            cancellationToken);

                    if (existingRelationship)
                    {
                        return "Unavailable";
                    }

                    var friendship = new CommunityFriendship
                    {
                        MemberOneId = memberOneId,
                        MemberTwoId = memberTwoId,
                        RequestedByMemberId = memberId,
                        Status = "Pending",
                        CreatedAtUtc = DateTime.UtcNow,
                        UpdatedAtUtc = DateTime.UtcNow
                    };

                    _db.CommunityFriendships.Add(friendship);

                    try
                    {
                        await _db.SaveChangesAsync(
                            cancellationToken);

                        await transaction.CommitAsync(
                            cancellationToken);
                    }
                    finally
                    {
                        _db.Entry(friendship).State =
                            EntityState.Detached;
                    }

                    return "Sent";
                });

            if (result == "Private")
            {
                return ReturnToMembers(T(
                    "Make your community profile visible before sending friend requests.",
                    "Rendez votre profil communautaire visible avant d'envoyer des demandes d'amitié."));
            }

            if (result != "Sent")
            {
                return ReturnToMembers(T(
                    "A new friend request cannot be sent at this time.",
                    "Une nouvelle demande d'amitié ne peut pas être envoyée actuellement."));
            }

            return ReturnToMembers(T(
                "Friend request sent successfully.",
                "Votre demande d'amitié a été envoyée."));
        }

        // ==========================================
        // ACCEPT FRIEND REQUEST
        // ==========================================

        [HttpPost("Accept")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Accept(
            int friendshipId,
            CancellationToken cancellationToken)
        {
            int? memberId =
                await GetMemberIdAsync(cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            DateTime now = DateTime.UtcNow;

            int updated = await _db.CommunityFriendships
                .Where(f =>
                    f.Id == friendshipId &&
                    f.Status == "Pending" &&
                    f.RequestedByMemberId != memberId.Value &&

                    (f.MemberOneId == memberId.Value ||
                     f.MemberTwoId == memberId.Value) &&

                    _db.CommunityProfiles.Any(p =>
                        p.MemberId == f.RequestedByMemberId &&
                        p.Member.EmailConfirmed) &&

                    !_db.CommunityBlocks.Any(b =>
                        (b.BlockerMemberId == f.MemberOneId &&
                         b.BlockedMemberId == f.MemberTwoId) ||

                        (b.BlockerMemberId == f.MemberTwoId &&
                         b.BlockedMemberId == f.MemberOneId)))

                .ExecuteUpdateAsync(setters => setters

                    .SetProperty(
                        f => f.Status,
                        "Accepted")

                    .SetProperty(
                        f => f.RespondedAtUtc,
                        (DateTime?)now)

                    .SetProperty(
                        f => f.UpdatedAtUtc,
                        (DateTime?)now),

                    cancellationToken);

            return ReturnToMembers(updated > 0
                ? T(
                    "You are now friends!",
                    "Vous êtes maintenant amis !")
                : T(
                    "This request is no longer available.",
                    "Cette demande n'est plus disponible."));
        }

        // ==========================================
        // DECLINE FRIEND REQUEST
        // ==========================================

        [HttpPost("Decline")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Decline(
            int friendshipId,
            CancellationToken cancellationToken)
        {
            int? memberId =
                await GetMemberIdAsync(cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            DateTime now = DateTime.UtcNow;

            int updated = await _db.CommunityFriendships
                .Where(f =>
                    f.Id == friendshipId &&
                    f.Status == "Pending" &&
                    f.RequestedByMemberId != memberId.Value &&
                    (f.MemberOneId == memberId.Value ||
                     f.MemberTwoId == memberId.Value))

                .ExecuteUpdateAsync(setters => setters

                    .SetProperty(
                        f => f.Status,
                        "Declined")

                    .SetProperty(
                        f => f.RespondedAtUtc,
                        (DateTime?)now)

                    .SetProperty(
                        f => f.UpdatedAtUtc,
                        (DateTime?)now),

                    cancellationToken);

            return ReturnToMembers(updated > 0
                ? T(
                    "Friend request declined.",
                    "Demande d'amitié refusée.")
                : T(
                    "This request is no longer available.",
                    "Cette demande n'est plus disponible."));
        }

        // ==========================================
        // CANCEL SENT FRIEND REQUEST
        // ==========================================

        [HttpPost("Cancel")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancel(
            int friendshipId,
            CancellationToken cancellationToken)
        {
            int? memberId =
                await GetMemberIdAsync(cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            int deleted = await _db.CommunityFriendships
                .Where(f =>
                    f.Id == friendshipId &&
                    f.Status == "Pending" &&
                    f.RequestedByMemberId == memberId.Value &&
                    (f.MemberOneId == memberId.Value ||
                     f.MemberTwoId == memberId.Value))

                .ExecuteDeleteAsync(cancellationToken);

            return ReturnToMembers(deleted > 0
                ? T(
                    "Friend request cancelled.",
                    "Demande d'amitié annulée.")
                : T(
                    "This request is no longer available.",
                    "Cette demande n'est plus disponible."));
        }

        // ==========================================
        // REMOVE FRIENDSHIP
        // ==========================================

        [HttpPost("Remove")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Remove(
            int friendshipId,
            CancellationToken cancellationToken)
        {
            int? memberId =
                await GetMemberIdAsync(cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            int deleted = await _db.CommunityFriendships
                .Where(f =>
                    f.Id == friendshipId &&
                    f.Status == "Accepted" &&
                    (f.MemberOneId == memberId.Value ||
                     f.MemberTwoId == memberId.Value))

                .ExecuteDeleteAsync(cancellationToken);

            return ReturnToMembers(deleted > 0
                ? T(
                    "Friendship removed.",
                    "Relation d'amitié supprimée.")
                : T(
                    "This friendship is no longer available.",
                    "Cette relation d'amitié n'est plus disponible."));
        }
    }
}