using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using System;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SengeleMinistries.Controllers
{
    [Authorize]
    [AutoValidateAntiforgeryToken]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [Route("CommunityPush")]
    public class CommunityPushController : Controller
    {
        public const string DeviceCookieName =
            ".SengeleMinistries.PushDevice";

        private const int MaxDevicesPerMember = 10;

        private readonly ApplicationDbContext _context;
        private readonly CommunityMessagingService _messagingService;
        private readonly CommunityPushService _pushService;
        private readonly ILogger<CommunityPushController> _logger;

        public CommunityPushController(
            ApplicationDbContext context,
            CommunityMessagingService messagingService,
            CommunityPushService pushService,
            ILogger<CommunityPushController> logger)
        {
            _context = context;
            _messagingService = messagingService;
            _pushService = pushService;
            _logger = logger;
        }

        // ==========================================
        // CLIENT CONFIGURATION
        // ==========================================

        [HttpGet("Config")]
        public async Task<IActionResult> Config(
            CancellationToken cancellationToken)
        {
            int memberId = GetMemberId();

            if (memberId <= 0)
            {
                return Unauthorized();
            }

            if (!await _messagingService.IsVerifiedMemberAsync(
                    memberId, cancellationToken))
            {
                return Forbid();
            }

            string? publicKey = _pushService.GetPublicKey();

            bool isSubscribed = false;

            if (publicKey != null &&
                Request.Cookies.TryGetValue(
                    DeviceCookieName, out string? deviceHash) &&
                IsValidDeviceHash(deviceHash))
            {
                DateTime now = DateTime.UtcNow;

                isSubscribed = await _context.CommunityPushSubscriptions
                    .AsNoTracking()
                    .AnyAsync(s => s.MemberId == memberId &&
                                   s.EndpointHash == deviceHash &&
                                   s.IsEnabled &&
                                   (s.ExpiresAtUtc == null ||
                                    s.ExpiresAtUtc > now),
                              cancellationToken);
            }

            return Json(new
            {
                success = true,
                enabled = publicKey != null,
                publicKey,
                isSubscribed
            });
        }

        // ==========================================
        // REGISTER A DEVICE SUBSCRIPTION
        // ==========================================

        [HttpPost("Subscribe")]
        [Consumes("application/json")]
        [RequestSizeLimit(16 * 1024)]
        public async Task<IActionResult> Subscribe(
            [FromBody] SubscribeRequest? request,
            CancellationToken cancellationToken)
        {
            int memberId = GetMemberId();

            if (memberId <= 0)
            {
                return Unauthorized();
            }

            if (!await _messagingService.IsVerifiedMemberAsync(
                    memberId, cancellationToken))
            {
                return Forbid();
            }

            if (!_pushService.IsEnabled)
            {
                return StatusCode(
                    StatusCodes.Status503ServiceUnavailable,
                    new { success = false, code = "push_disabled" });
            }

            if (!ModelState.IsValid ||
                request == null ||
                request.Keys == null ||
                !CommunityPushService.IsAllowedEndpoint(request.Endpoint) ||
                !IsValidClientPublicKey(request.Keys.P256dh) ||
                !TryDecodeKey(request.Keys.Auth, 16, out _) ||
                !TryParseExpiration(
                    request.ExpirationTime, out DateTime? expiresAtUtc))
            {
                return BadRequest(new
                {
                    success = false,
                    code = "invalid_subscription"
                });
            }

            string endpoint = request.Endpoint!;
            string endpointHash = HashEndpoint(endpoint);

            string p256dh = request.Keys.P256dh!;
            string authSecret = request.Keys.Auth!;

            string language = CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr" ? "fr" : "en";

            DateTime now = DateTime.UtcNow;

            try
            {
                // A transaction protects the per-member device limit
                // when several devices subscribe at the same time.
                await using var transaction =
                    await _context.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable,
                        cancellationToken);

                var record = await _context.CommunityPushSubscriptions
                    .SingleOrDefaultAsync(
                        s => s.EndpointHash == endpointHash,
                        cancellationToken);

                // Never transfer an existing device from another member.
                if (record != null && record.MemberId != memberId)
                {
                    return Conflict(new
                    {
                        success = false,
                        code = "subscription_conflict"
                    });
                }

                int existingId = record?.Id ?? 0;

                int otherActiveDevices =
                    await _context.CommunityPushSubscriptions.CountAsync(
                        s => s.MemberId == memberId &&
                             s.Id != existingId &&
                             s.IsEnabled &&
                             (s.ExpiresAtUtc == null ||
                              s.ExpiresAtUtc > now),
                        cancellationToken);

                if (otherActiveDevices >= MaxDevicesPerMember)
                {
                    return Conflict(new
                    {
                        success = false,
                        code = "device_limit"
                    });
                }

                // Remove obsolete records for the current member only.
                // Preserve the current record if this is a renewal.
                await _context.CommunityPushSubscriptions
                    .Where(s => s.MemberId == memberId &&
                                s.Id != existingId &&
                                (!s.IsEnabled ||
                                 (s.ExpiresAtUtc != null &&
                                  s.ExpiresAtUtc <= now)))
                    .ExecuteDeleteAsync(cancellationToken);

                if (record == null)
                {
                    record = new CommunityPushSubscription
                    {
                        MemberId = memberId,
                        EndpointHash = endpointHash,
                        CreatedAtUtc = now
                    };

                    _context.CommunityPushSubscriptions.Add(record);
                }

                record.Endpoint = endpoint;
                record.P256dh = p256dh;
                record.AuthSecret = authSecret;
                record.Language = language;
                record.IsEnabled = true;
                record.UpdatedAtUtc = now;
                record.ExpiresAtUtc = expiresAtUtc;

                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                // This cookie will also allow server-side revocation
                // for this specific device during member logout.
                Response.Cookies.Append(
                    DeviceCookieName,
                    endpointHash,
                    new CookieOptions
                    {
                        HttpOnly = true,
                        Secure = true,
                        SameSite = SameSiteMode.Lax,
                        IsEssential = true,
                        Path = "/",
                        Expires = DateTimeOffset.UtcNow.AddDays(365)
                    });

                return Json(new
                {
                    success = true,
                    isSubscribed = true
                });
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (DbUpdateException ex)
                when (ex.InnerException is SqlException sql &&
                      (sql.Number == 2601 ||
                       sql.Number == 2627 ||
                       sql.Number == 1205))
            {
                return Conflict(new
                {
                    success = false,
                    code = "retry_subscription"
                });
            }
            catch (SqlException ex) when (ex.Number == 1205)
            {
                return Conflict(new
                {
                    success = false,
                    code = "retry_subscription"
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Community push registration failed ({ErrorType}).",
                    ex.GetType().Name);

                return StatusCode(
                    StatusCodes.Status503ServiceUnavailable,
                    new { success = false, code = "subscription_unavailable" });
            }
        }

        // ==========================================
        // DISABLE THIS DEVICE
        // ==========================================

        [HttpPost("Unsubscribe")]
        [Consumes("application/json")]
        [RequestSizeLimit(16 * 1024)]
        public async Task<IActionResult> Unsubscribe(
            [FromBody] UnsubscribeRequest? request,
            CancellationToken cancellationToken)
        {
            int memberId = GetMemberId();

            if (memberId <= 0)
            {
                return Unauthorized();
            }

            // Allow an authenticated member to opt out even when
            // Web Push is disabled or their profile is unverified.
            if (!ModelState.IsValid || request == null)
            {
                return BadRequest(new
                {
                    success = false,
                    code = "invalid_subscription"
                });
            }

            Request.Cookies.TryGetValue(
                DeviceCookieName,
                out string? deviceHash);

            string? endpointHash;

            if (!string.IsNullOrEmpty(request.Endpoint))
            {
                if (request.Endpoint.Length > 4096)
                {
                    return BadRequest(new
                    {
                        success = false,
                        code = "invalid_subscription"
                    });
                }

                endpointHash = HashEndpoint(request.Endpoint);
            }
            else
            {
                endpointHash = IsValidDeviceHash(deviceHash)
                    ? deviceHash
                    : null;
            }

            try
            {
                if (endpointHash != null)
                {
                    DateTime now = DateTime.UtcNow;

                    await _context.CommunityPushSubscriptions
                        .Where(s => s.MemberId == memberId &&
                                    s.EndpointHash == endpointHash &&
                                    s.IsEnabled)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(s => s.IsEnabled, false)
                            .SetProperty(s => s.UpdatedAtUtc, now),
                            cancellationToken);
                }

                if (endpointHash == null ||
                    string.Equals(
                        deviceHash, endpointHash,
                        StringComparison.Ordinal))
                {
                    Response.Cookies.Delete(
                        DeviceCookieName,
                        new CookieOptions
                        {
                            HttpOnly = true,
                            Secure = true,
                            SameSite = SameSiteMode.Lax,
                            Path = "/"
                        });
                }

                return Json(new
                {
                    success = true,
                    isSubscribed = false
                });
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Community push revocation failed ({ErrorType}).",
                    ex.GetType().Name);

                return StatusCode(
                    StatusCodes.Status503ServiceUnavailable,
                    new { success = false, code = "unsubscribe_unavailable" });
            }
        }

        // ==========================================
        // MEMBER IDENTITY AND ENDPOINT HASH
        // ==========================================

        private int GetMemberId()
        {
            return int.TryParse(
                       User.FindFirst("MemberId")?.Value,
                       NumberStyles.None,
                       CultureInfo.InvariantCulture,
                       out int memberId) &&
                   memberId > 0
                ? memberId
                : 0;
        }

        private static string HashEndpoint(string endpoint)
        {
            return Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
        }

        public static bool IsValidDeviceHash(string? hash)
        {
            return hash is { Length: 64 } &&
                hash.All(c =>
                    c is >= '0' and <= '9' or >= 'A' and <= 'F');
        }

        // ==========================================
        // BROWSER SUBSCRIPTION VALIDATION
        // ==========================================

        private static bool TryDecodeKey(
            string? key,
            int expectedBytes,
            out byte[] bytes)
        {
            bytes = Array.Empty<byte>();

            int expectedLength = (expectedBytes * 8 + 5) / 6;

            if (key == null ||
                key.Length != expectedLength ||
                key.Any(c => !char.IsAsciiLetterOrDigit(c) &&
                             c != '-' && c != '_'))
            {
                return false;
            }

            try
            {
                string base64 = key.Replace('-', '+').Replace('_', '/');

                base64 = base64.PadRight(
                    (base64.Length + 3) / 4 * 4, '=');

                bytes = Convert.FromBase64String(base64);

                return bytes.Length == expectedBytes &&
                    Convert.ToBase64String(bytes)
                        .TrimEnd('=')
                        .Replace('+', '-')
                        .Replace('/', '_') == key;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static bool IsValidClientPublicKey(string? key)
        {
            if (!TryDecodeKey(key, 65, out byte[] bytes) ||
                bytes[0] != 4)
            {
                return false;
            }

            try
            {
                using var ecdh = ECDiffieHellman.Create(
                    new ECParameters
                    {
                        Curve = ECCurve.NamedCurves.nistP256,
                        Q = new ECPoint
                        {
                            X = bytes[1..33],
                            Y = bytes[33..65]
                        }
                    });

                return true;
            }
            catch (CryptographicException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool TryParseExpiration(
            long? expirationTime,
            out DateTime? expiresAtUtc)
        {
            expiresAtUtc = null;

            if (!expirationTime.HasValue)
            {
                return true;
            }

            try
            {
                expiresAtUtc = DateTimeOffset
                    .FromUnixTimeMilliseconds(expirationTime.Value)
                    .UtcDateTime;

                return expiresAtUtc > DateTime.UtcNow;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        // ==========================================
        // JSON REQUEST MODELS
        // ==========================================

        public sealed class SubscribeRequest
        {
            public string? Endpoint { get; set; }

            public long? ExpirationTime { get; set; }

            public SubscriptionKeys? Keys { get; set; }
        }

        public sealed class SubscriptionKeys
        {
            public string? P256dh { get; set; }

            public string? Auth { get; set; }
        }

        public sealed class UnsubscribeRequest
        {
            public string? Endpoint { get; set; }
        }
    }
}
