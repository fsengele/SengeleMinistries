using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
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

        private IActionResult ReturnToMembers(
            string message)
        {
            TempData["FriendshipMessage"] = message;

            return RedirectToAction(
                "Members",
                "Community");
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

            bool senderIsDiscoverable =
                await _db.CommunityProfiles.AnyAsync(
                    p => p.MemberId == memberId &&
                         p.IsDiscoverable,
                    cancellationToken);

            if (!senderIsDiscoverable)
            {
                return ReturnToMembers(T(
                    "Make your community profile visible before sending friend requests.",
                    "Rendez votre profil communautaire visible avant d'envoyer des demandes d'amitié."));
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
                return ReturnToMembers(T(
                    "This member is unavailable for friend requests.",
                    "Ce membre n'est pas disponible pour recevoir des demandes d'amitié."));
            }

            int memberOneId =
                Math.Min(memberId, targetMemberId);

            int memberTwoId =
                Math.Max(memberId, targetMemberId);

            bool existingRelationship =
                await _db.CommunityFriendships.AnyAsync(
                    f => f.MemberOneId == memberOneId &&
                         f.MemberTwoId == memberTwoId,
                    cancellationToken);

            if (existingRelationship)
            {
                return ReturnToMembers(T(
                    "A new friend request cannot be sent at this time.",
                    "Une nouvelle demande d'amitié ne peut pas être envoyée actuellement."));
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
            }
            catch (DbUpdateException)
            {
                _db.Entry(friendship).State =
                    EntityState.Detached;

                bool duplicate =
                    await _db.CommunityFriendships
                        .AnyAsync(f =>
                            f.MemberOneId == memberOneId &&
                            f.MemberTwoId == memberTwoId,
                            cancellationToken);

                if (duplicate)
                {
                    return ReturnToMembers(T(
                        "A new friend request cannot be sent at this time.",
                        "Une nouvelle demande d'amitié ne peut pas être envoyée actuellement."));
                }

                throw;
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
                        p.Member.EmailConfirmed))
                .ExecuteUpdateAsync(setters => setters

                    .SetProperty(
                        f => f.Status, "Accepted")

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
                        f => f.Status, "Declined")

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