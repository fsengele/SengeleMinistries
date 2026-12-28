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
    [Route("Community/Blocks")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public class CommunityBlockController : Controller
    {
        private readonly ApplicationDbContext _db;

        public CommunityBlockController(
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
        // BLOCKED MEMBERS LIST
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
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

            var query =
                from block in _db.CommunityBlocks.AsNoTracking()

                join profile in _db.CommunityProfiles.AsNoTracking()

                    on block.BlockedMemberId
                    equals profile.MemberId

                where block.BlockerMemberId == memberId

                select new CommunityMemberSummary
                {
                    MemberId = profile.MemberId,
                    DisplayName = profile.DisplayName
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
                .OrderBy(p => p.DisplayName)
                .ThenBy(p => p.MemberId)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(cancellationToken);

            var model = new CommunityDirectoryViewModel
            {
                Page = page,
                PageSize = pageSize,
                TotalMembers = totalMembers,
                Members = members
            };

            return View(model);
        }

        // ==========================================
        // BLOCK A COMMUNITY MEMBER
        // ==========================================

        [HttpPost("Block")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Block(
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

            bool blocked = await strategy.ExecuteAsync(
                async () =>
                {
                    await using var transaction =
                        await _db.Database.BeginTransactionAsync(
                            IsolationLevel.Serializable,
                            cancellationToken);

                    bool alreadyBlocked =
                        await _db.CommunityBlocks.AnyAsync(
                            b =>
                                b.BlockerMemberId == memberId &&
                                b.BlockedMemberId == targetMemberId,
                            cancellationToken);

                    if (!alreadyBlocked)
                    {
                        bool targetAvailable =
                            await _db.CommunityProfiles.AnyAsync(
                                p =>
                                    p.MemberId == targetMemberId &&
                                    (
                                        (p.IsDiscoverable &&
                                         p.Member.EmailConfirmed)

                                        ||

                                        _db.CommunityFriendships.Any(f =>
                                            f.MemberOneId == memberOneId &&
                                            f.MemberTwoId == memberTwoId)
                                    ),
                                cancellationToken);

                        if (!targetAvailable)
                        {
                            await transaction.CommitAsync(
                                cancellationToken);

                            return false;
                        }

                        var block = new CommunityBlock
                        {
                            BlockerMemberId = memberId,
                            BlockedMemberId = targetMemberId,
                            CreatedAtUtc = DateTime.UtcNow
                        };

                        _db.CommunityBlocks.Add(block);

                        try
                        {
                            await _db.SaveChangesAsync(
                                cancellationToken);
                        }
                        finally
                        {
                            _db.Entry(block).State =
                                EntityState.Detached;
                        }
                    }

                    // Remove existing friendships
                    // and pending friend requests.

                    await _db.CommunityFriendships
                        .Where(f =>
                            f.MemberOneId == memberOneId &&
                            f.MemberTwoId == memberTwoId &&
                            (f.Status == "Accepted" ||
                             f.Status == "Pending"))
                        .ExecuteDeleteAsync(
                            cancellationToken);

                    await transaction.CommitAsync(
                        cancellationToken);

                    return true;
                });

            TempData["BlockMessage"] = blocked
                ? T(
                    "This member has been blocked.",
                    "Ce membre a été bloqué.")
                : T(
                    "This member is unavailable.",
                    "Ce membre n'est pas disponible.");

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // UNBLOCK A COMMUNITY MEMBER
        // ==========================================

        [HttpPost("Unblock")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Unblock(
            int targetMemberId,
            CancellationToken cancellationToken)
        {
            int? currentMemberId =
                await GetMemberIdAsync(cancellationToken);

            if (!currentMemberId.HasValue)
            {
                return Forbid();
            }

            if (targetMemberId <= 0 ||
                targetMemberId == currentMemberId.Value)
            {
                return BadRequest();
            }

            int deleted = await _db.CommunityBlocks
                .Where(b =>
                    b.BlockerMemberId == currentMemberId.Value &&
                    b.BlockedMemberId == targetMemberId)
                .ExecuteDeleteAsync(cancellationToken);

            TempData["BlockMessage"] = deleted > 0
                ? T(
                    "This member has been unblocked.",
                    "Ce membre a été débloqué.")
                : T(
                    "No active block was found.",
                    "Aucun blocage actif n'a été trouvé.");

            return RedirectToAction(nameof(Index));
        }
    }
}