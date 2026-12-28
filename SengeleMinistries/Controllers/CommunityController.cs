using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Authorize]
    [Route("Community")]
    public class CommunityController : Controller
    {
        private readonly ApplicationDbContext _db;

        public CommunityController(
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
        // CURRENT AUTHENTICATED MEMBER
        // ==========================================

        private async Task<Member?> GetCurrentMemberAsync(
            CancellationToken cancellationToken)
        {
            string? claim =
                User.FindFirst("MemberId")?.Value;

            if (!int.TryParse(claim, out int memberId) ||
                memberId <= 0)
            {
                return null;
            }

            return await _db.Members
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    m => m.Id == memberId,
                    cancellationToken);
        }

        private IActionResult EmailConfirmationRequired()
        {
            // Preserve the authorization failure while rendering
            // a helpful, localized page instead of raw text.
            Response.Headers["Cache-Control"] = "no-store";

            var result = View("EmailConfirmationRequired");
            result.StatusCode = 403;

            return result;
        }

        // ==========================================
        // COMMUNITY HOME
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
            CancellationToken cancellationToken)
        {
            var member = await GetCurrentMemberAsync(
                cancellationToken);

            if (member == null)
            {
                return Forbid();
            }

            if (!member.EmailConfirmed)
            {
                return EmailConfirmationRequired();
            }

            var profile = await _db.CommunityProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.MemberId == member.Id,
                    cancellationToken);

            if (profile == null)
            {
                return RedirectToAction(nameof(Join));
            }

            return View(profile);
        }

        // ==========================================
        // JOIN SENGELE GLOBAL COMMUNITY
        // ==========================================

        [HttpGet("Join")]
        public async Task<IActionResult> Join(
            CancellationToken cancellationToken)
        {
            var member = await GetCurrentMemberAsync(
                cancellationToken);

            if (member == null)
            {
                return Forbid();
            }

            if (!member.EmailConfirmed)
            {
                return EmailConfirmationRequired();
            }

            bool alreadyJoined =
                await _db.CommunityProfiles.AnyAsync(
                    p => p.MemberId == member.Id,
                    cancellationToken);

            if (alreadyJoined)
            {
                return RedirectToAction(nameof(Index));
            }

            var model = new CommunityProfileViewModel
            {
                DisplayName = member.FirstName,
                PreferredLanguage = IsFrench ? "fr" : "en",
                IsDiscoverable = false,
                AllowFriendRequests = false
            };

            ViewData["IsEdit"] = false;

            return View(model);
        }

        // ==========================================
        // EDIT COMMUNITY PROFILE
        // ==========================================

        [HttpGet("EditProfile")]
        public async Task<IActionResult> EditProfile(
            CancellationToken cancellationToken)
        {
            var member = await GetCurrentMemberAsync(
                cancellationToken);

            if (member == null)
            {
                return Forbid();
            }

            if (!member.EmailConfirmed)
            {
                return EmailConfirmationRequired();
            }

            var profile = await _db.CommunityProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    p => p.MemberId == member.Id,
                    cancellationToken);

            if (profile == null)
            {
                return RedirectToAction(nameof(Join));
            }

            var model = new CommunityProfileViewModel
            {
                DisplayName = profile.DisplayName,
                Bio = profile.Bio,
                CountryCode = profile.CountryCode,
                State = profile.State,
                City = profile.City,
                PreferredLanguage =
                    profile.PreferredLanguage,
                IsDiscoverable =
                    profile.IsDiscoverable,
                AllowFriendRequests =
                    profile.AllowFriendRequests
            };

            ViewData["IsEdit"] = true;

            return View("Join", model);
        }

        // ==========================================
        // SAVE COMMUNITY PROFILE
        // ==========================================

        [HttpPost("SaveProfile")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SaveProfile(
            CommunityProfileViewModel model,
            CancellationToken cancellationToken)
        {
            var member = await GetCurrentMemberAsync(
                cancellationToken);

            if (member == null)
            {
                return Forbid();
            }

            if (!member.EmailConfirmed)
            {
                return EmailConfirmationRequired();
            }

            var profile = await _db.CommunityProfiles
                .FirstOrDefaultAsync(
                    p => p.MemberId == member.Id,
                    cancellationToken);

            bool isNewProfile = profile == null;

            if (string.IsNullOrWhiteSpace(model.DisplayName) ||
                model.DisplayName.Trim().Length < 2)
            {
                ModelState.AddModelError(
                    nameof(model.DisplayName),
                    T(
                        "Please enter a valid display name.",
                        "Veuillez saisir un nom communautaire valide."));
            }

            if (!ModelState.IsValid)
            {
                ViewData["IsEdit"] = !isNewProfile;

                return View("Join", model);
            }

            if (profile == null)
            {
                profile = new CommunityProfile
                {
                    MemberId = member.Id,
                    JoinedAtUtc = DateTime.UtcNow
                };

                _db.CommunityProfiles.Add(profile);
            }

            profile.DisplayName =
                model.DisplayName.Trim();

            profile.Bio =
                CleanText(model.Bio);

            profile.CountryCode =
                CleanText(model.CountryCode)?
                    .ToUpperInvariant();

            profile.State =
                CleanText(model.State);

            profile.City =
                CleanText(model.City);

            profile.PreferredLanguage =
                model.PreferredLanguage == "fr"
                    ? "fr"
                    : "en";

            profile.IsDiscoverable =
                model.IsDiscoverable;

            profile.AllowFriendRequests =
                model.AllowFriendRequests;

            profile.UpdatedAtUtc =
                DateTime.UtcNow;

            try
            {
                await _db.SaveChangesAsync(
                    cancellationToken);
            }
            catch (DbUpdateException)
                when (isNewProfile)
            {
                _db.Entry(profile).State =
                    EntityState.Detached;

                bool alreadyCreated =
                    await _db.CommunityProfiles
                        .AsNoTracking()
                        .AnyAsync(
                            p => p.MemberId == member.Id,
                            cancellationToken);

                if (alreadyCreated)
                {
                    return RedirectToAction(nameof(Index));
                }

                throw;
            }

            TempData["CommunitySuccess"] =
                isNewProfile
                    ? T(
                        "Welcome to Sengele Global Community!",
                        "Bienvenue dans Sengele Global Community !")
                    : T(
                        "Your community profile has been updated.",
                        "Votre profil communautaire a été mis à jour.");

            return RedirectToAction(nameof(Index));
        }
        // ==========================================
        // INTERNATIONAL COMMUNITY DIRECTORY
        // ==========================================

        [HttpGet("Members")]
        [ResponseCache(
            NoStore = true,
            Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Members(
            string? search,
            string? countryCode,
            string? state,
            string? city,
            int page = 1,
            CancellationToken cancellationToken = default)
        {
            var member = await GetCurrentMemberAsync(
                cancellationToken);

            if (member == null)
            {
                return Forbid();
            }

            if (!member.EmailConfirmed)
            {
                return EmailConfirmationRequired();
            }

            bool hasCommunityProfile =
                await _db.CommunityProfiles.AnyAsync(
                    p => p.MemberId == member.Id,
                    cancellationToken);

            if (!hasCommunityProfile)
            {
                return RedirectToAction(nameof(Join));
            }

            search = CleanText(search);
            countryCode = CleanText(countryCode)?
                .ToUpperInvariant();

            state = CleanText(state);
            city = CleanText(city);

            if (search?.Length > 80 ||
                state?.Length > 100 ||
                city?.Length > 100 ||
                (countryCode != null &&
                    (countryCode.Length != 2 ||
                     countryCode.Any(c =>
                         c < 'A' || c > 'Z'))))
            {
                return BadRequest(T(
                    "Invalid search criteria.",
                    "Critères de recherche invalides."));
            }

            const int pageSize = 12;

            // Only verified and discoverable profiles.

            var query = _db.CommunityProfiles
    .AsNoTracking()
    .Where(p =>
        p.MemberId != member.Id &&
        p.Member.EmailConfirmed &&
        p.IsDiscoverable &&
        !_db.CommunityBlocks.Any(b =>
            (b.BlockerMemberId == member.Id &&
             b.BlockedMemberId == p.MemberId) ||
            (b.BlockerMemberId == p.MemberId &&
             b.BlockedMemberId == member.Id)));

            // ==========================================
            // SEARCH BY MEMBER NAME
            // ==========================================

            if (!string.IsNullOrWhiteSpace(search))
            {
                query = query.Where(p =>
                    p.DisplayName.Contains(search));
            }

            // ==========================================
            // SEARCH BY COUNTRY
            // ==========================================

            if (!string.IsNullOrWhiteSpace(countryCode))
            {
                query = query.Where(p =>
                    p.CountryCode == countryCode);
            }

            // ==========================================
            // SEARCH BY STATE OR PROVINCE
            // ==========================================

            if (!string.IsNullOrWhiteSpace(state))
            {
                query = query.Where(p =>
                    p.State != null &&
                    p.State.Contains(state));
            }

            // ==========================================
            // SEARCH BY CITY
            // ==========================================

            if (!string.IsNullOrWhiteSpace(city))
            {
                query = query.Where(p =>
                    p.City != null &&
                    p.City.Contains(city));
            }

            // ==========================================
            // PAGINATION
            // ==========================================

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
                .Select(p => new CommunityMemberSummary
                {
                    MemberId = p.MemberId,
                    DisplayName = p.DisplayName,
                    Bio = p.Bio,
                    CountryCode = p.CountryCode,
                    State = p.State,
                    City = p.City,
                    ProfileImageUrl = p.ProfileImageUrl,
                    AllowFriendRequests =
                        p.AllowFriendRequests
                })
                .ToListAsync(cancellationToken);

            // ==========================================
            // FRIENDSHIP STATUS FOR DIRECTORY MEMBERS
            // ==========================================

            var visibleMemberIds = members
                .Select(p => p.MemberId)
                .ToList();

            var friendships = await _db.CommunityFriendships
                .AsNoTracking()
                .Where(f =>
                    (f.MemberOneId == member.Id &&
                     visibleMemberIds.Contains(f.MemberTwoId)) ||
                    (f.MemberTwoId == member.Id &&
                     visibleMemberIds.Contains(f.MemberOneId)))
                .ToListAsync(cancellationToken);

            var friendshipLookup = friendships.ToDictionary(
                f => f.MemberOneId == member.Id
                    ? f.MemberTwoId
                    : f.MemberOneId);

            foreach (var item in members)
            {
                if (!friendshipLookup.TryGetValue(
                    item.MemberId,
                    out var friendship))
                {
                    continue;
                }

                item.FriendshipId = friendship.Id;

                item.FriendshipState = friendship.Status switch
                {
                    "Accepted" => "Friends",

                    "Pending" =>
                        friendship.RequestedByMemberId == member.Id
                            ? "Sent"
                            : "Received",

                    _ => "Unavailable"
                };
            }

            var model = new CommunityDirectoryViewModel
            {
                Search = search,
                CountryCode = countryCode,
                State = state,
                City = city,
                Page = page,
                PageSize = pageSize,
                TotalMembers = totalMembers,
                Members = members
            };

            return View(model);
        }

        // ==========================================
        // OPTIONAL PROFILE INFORMATION
        // ==========================================

        private static string? CleanText(string? value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? null
                : value.Trim();
        }
    }
}
