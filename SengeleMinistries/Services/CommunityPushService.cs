using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SengeleMinistries.Services
{
    public class CommunityPushService
    {
        private readonly ApplicationDbContext _context;
        private readonly CommunityMessagingService _messagingService;
        private readonly IConfiguration _configuration;
        private readonly ILogger<CommunityPushService> _logger;

        private const int MaxDevicesPerMember = 10;
        private const int NotificationLifetimeSeconds = 3600;

        // Reuse HTTP connections and never follow redirects.
        private static readonly HttpClient PushHttpClient = new(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                ConnectTimeout = TimeSpan.FromSeconds(5),
                PooledConnectionLifetime = TimeSpan.FromMinutes(10)
            })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };

        private static readonly PushServiceClient PushClient = new(
            PushHttpClient)
        {
            AutoRetryAfter = false
        };

        public CommunityPushService(
            ApplicationDbContext context,
            CommunityMessagingService messagingService,
            IConfiguration configuration,
            ILogger<CommunityPushService> logger)
        {
            _context = context;
            _messagingService = messagingService;
            _configuration = configuration;
            _logger = logger;
        }

        // ==========================================
        // WEB PUSH CONFIGURATION
        // ==========================================

        public bool IsEnabled => GetSettings() is not null;

        public string? GetPublicKey()
        {
            return GetSettings()?.PublicKey;
        }

        private (string PublicKey, string PrivateKey, string Subject)?
            GetSettings()
        {
            if (!bool.TryParse(
                    _configuration["WebPush:Enabled"], out bool enabled)
                || !enabled)
            {
                return null;
            }

            string? publicKey = _configuration["WebPush:PublicKey"];
            string? privateKey = _configuration["WebPush:PrivateKey"];
            string? subject = _configuration["WebPush:Subject"];

            if (publicKey is not { Length: 87 } ||
                privateKey is not { Length: 43 } ||
                !Uri.TryCreate(subject, UriKind.Absolute, out var subjectUri) ||
                (subjectUri.Scheme != Uri.UriSchemeHttps &&
                 subjectUri.Scheme != Uri.UriSchemeMailto))
            {
                return null;
            }

            return (publicKey, privateKey, subject!);
        }

        // ==========================================
        // ALLOWED PUSH PROVIDERS
        // ==========================================

        public static bool IsAllowedEndpoint(string? endpoint)
        {
            if (string.IsNullOrWhiteSpace(endpoint) ||
                endpoint.Length > 4096 ||
                !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
                !uri.IsWellFormedOriginalString() ||
                uri.Scheme != Uri.UriSchemeHttps ||
                uri.Port != 443 ||
                uri.HostNameType != UriHostNameType.Dns ||
                !string.IsNullOrEmpty(uri.UserInfo) ||
                !string.IsNullOrEmpty(uri.Fragment) ||
                uri.AbsolutePath == "/")
            {
                return false;
            }

            string host = uri.IdnHost;

            return host.Equals(
                       "fcm.googleapis.com",
                       StringComparison.OrdinalIgnoreCase)
                || host.Equals(
                       "updates.push.services.mozilla.com",
                       StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(
                       ".push.apple.com",
                       StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(
                       ".notify.windows.com",
                       StringComparison.OrdinalIgnoreCase);
        }

        // ==========================================
        // SEND A PRIVATE MESSAGE NOTIFICATION
        // ==========================================

        // Call only after an authorized message has been saved.
        // The caller must determine the recipient from the saved message.
        public async Task SendMessageNotificationAsync(
            int recipientMemberId,
            int conversationId,
            CancellationToken cancellationToken = default)
        {
            var settings = GetSettings();

            if (settings is null ||
                recipientMemberId <= 0 ||
                conversationId <= 0)
            {
                return;
            }

            try
            {
                if (!await _messagingService.IsVerifiedMemberAsync(
                        recipientMemberId, cancellationToken))
                {
                    return;
                }

                DateTime now = DateTime.UtcNow;

                var subscriptions = await _context.CommunityPushSubscriptions
                    .AsNoTracking()
                    .Where(s => s.MemberId == recipientMemberId &&
                                s.IsEnabled &&
                                (s.ExpiresAtUtc == null ||
                                 s.ExpiresAtUtc > now))
                    .OrderByDescending(s => s.UpdatedAtUtc)
                    .Take(MaxDevicesPerMember)
                    .ToListAsync(cancellationToken);

                if (subscriptions.Count == 0)
                {
                    return;
                }

                var keys = settings.Value;

                using var authentication = new VapidAuthentication(
                    keys.PublicKey, keys.PrivateKey)
                {
                    Subject = keys.Subject
                };

                foreach (var subscription in subscriptions)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    await SendToDeviceAsync(
                        subscription,
                        conversationId,
                        authentication,
                        cancellationToken);
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // No endpoint, encryption key, message text or
                // raw exception details in application logs.
                _logger.LogWarning(
                    "Community push operation failed ({ErrorType}).",
                    ex.GetType().Name);
            }
        }

        // ==========================================
        // SEND TO ONE SUBSCRIBED DEVICE
        // ==========================================

        private async Task SendToDeviceAsync(
            CommunityPushSubscription record,
            int conversationId,
            VapidAuthentication authentication,
            CancellationToken cancellationToken)
        {
            try
            {
                if (!IsAllowedEndpoint(record.Endpoint))
                {
                    await DisableSubscriptionAsync(
                        record, cancellationToken);

                    return;
                }

                // Check that this device still belongs to the same member
                // and was not disabled or replaced since it was selected.
                DateTime now = DateTime.UtcNow;

                bool isCurrent = await _context.CommunityPushSubscriptions
                    .AsNoTracking()
                    .AnyAsync(s => s.Id == record.Id &&
                                   s.MemberId == record.MemberId &&
                                   s.UpdatedAtUtc == record.UpdatedAtUtc &&
                                   s.IsEnabled &&
                                   (s.ExpiresAtUtc == null ||
                                    s.ExpiresAtUtc > now),
                              cancellationToken);

                if (!isCurrent)
                {
                    return;
                }

                var subscription = new PushSubscription
                {
                    Endpoint = record.Endpoint,
                    Keys = new Dictionary<string, string>
                    {
                        ["p256dh"] = record.P256dh,
                        ["auth"] = record.AuthSecret
                    }
                };

                // No sender name or private message content is included.
                // The service worker supplies the localized notification.
                string payload = JsonSerializer.Serialize(new
                {
                    type = "community-message",
                    language = record.Language == "fr" ? "fr" : "en",
                    conversationId
                });

                var message = new PushMessage(payload)
                {
                    TimeToLive = NotificationLifetimeSeconds,
                    Urgency = PushMessageUrgency.Normal
                };

                await PushClient.RequestPushMessageDeliveryAsync(
                    subscription,
                    message,
                    authentication,
                    VapidAuthenticationScheme.Vapid,
                    cancellationToken);
            }
            catch (PushServiceClientException ex)
                when (ex.StatusCode == HttpStatusCode.NotFound ||
                      ex.StatusCode == HttpStatusCode.Gone)
            {
                await DisableSubscriptionAsync(
                    record, cancellationToken);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (PushServiceClientException ex)
            {
                _logger.LogWarning(
                    "Community push provider returned HTTP {StatusCode}.",
                    (int)ex.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Community push device delivery failed ({ErrorType}).",
                    ex.GetType().Name);
            }
        }

        // ==========================================
        // DISABLE AN INVALID OR EXPIRED SUBSCRIPTION
        // ==========================================

        private async Task DisableSubscriptionAsync(
            CommunityPushSubscription record,
            CancellationToken cancellationToken)
        {
            try
            {
                DateTime now = DateTime.UtcNow;

                await _context.CommunityPushSubscriptions
                    .Where(s => s.Id == record.Id &&
                                s.MemberId == record.MemberId &&
                                s.UpdatedAtUtc == record.UpdatedAtUtc &&
                                s.IsEnabled)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(s => s.IsEnabled, false)
                        .SetProperty(s => s.UpdatedAtUtc, now),
                        cancellationToken);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "Community push subscription cleanup failed ({ErrorType}).",
                    ex.GetType().Name);
            }
        }
    }
}
