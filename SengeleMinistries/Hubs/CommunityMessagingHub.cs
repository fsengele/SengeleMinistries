
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SengeleMinistries.Services;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;

namespace SengeleMinistries.Hubs
{
    [Authorize]
    public class CommunityMessagingHub : Hub
    {
        private readonly CommunityMessagingService _messagingService;

        // ==========================================
        // MEMBER PRESENCE TRACKING
        // ==========================================

        private static readonly object PresenceLock = new();

        private static readonly Dictionary<int, HashSet<string>>
            OnlineMembers = new();

        private const string VerifiedMemberKey =
            "VerifiedCommunityMemberId";

        private const string LastTypingKey =
            "LastCommunityTypingNotification";

        public CommunityMessagingHub(
            CommunityMessagingService messagingService)
        {
            _messagingService = messagingService;
        }

        // ==========================================
        // PRIVATE MEMBER NOTIFICATION GROUP
        // ==========================================

        public static string MemberGroup(int memberId)
        {
            return "sengele-member-" +
                memberId.ToString(CultureInfo.InvariantCulture);
        }

        // ==========================================
        // VERIFIED CONNECTION IDENTITY
        // ==========================================

        private int GetVerifiedMemberId()
        {
            if (Context.Items.TryGetValue(
                VerifiedMemberKey,
                out var value) &&
                value is int memberId &&
                memberId > 0)
            {
                return memberId;
            }

            throw new HubException("Unauthorized member.");
        }

        // ==========================================
        // CHECK MEMBER ONLINE STATUS
        // ==========================================

        public static bool IsMemberOnline(int memberId)
        {
            if (memberId <= 0)
            {
                return false;
            }

            lock (PresenceLock)
            {
                return OnlineMembers.TryGetValue(
                    memberId,
                    out var connections) &&
                    connections.Count > 0;
            }
        }

        // ==========================================
        // REGISTER MEMBER CONNECTION
        // ==========================================

        private static bool RegisterConnection(
            int memberId,
            string connectionId)
        {
            lock (PresenceLock)
            {
                if (!OnlineMembers.TryGetValue(
                    memberId,
                    out var connections))
                {
                    connections = new HashSet<string>();

                    OnlineMembers[memberId] = connections;
                }

                bool wasOffline = connections.Count == 0;

                connections.Add(connectionId);

                return wasOffline;
            }
        }

        // ==========================================
        // REMOVE MEMBER CONNECTION
        // ==========================================

        private static bool RemoveConnection(
            int memberId,
            string connectionId)
        {
            lock (PresenceLock)
            {
                if (!OnlineMembers.TryGetValue(
                    memberId,
                    out var connections))
                {
                    return false;
                }

                if (!connections.Remove(connectionId))
                {
                    return false;
                }

                if (connections.Count > 0)
                {
                    return false;
                }

                OnlineMembers.Remove(memberId);

                return true;
            }
        }

        // ==========================================
        // SECURE PRESENCE NOTIFICATION
        // ==========================================

        private async Task NotifyPresenceChangedAsync(
            int memberId,
            bool isOnline,
            CancellationToken cancellationToken = default)
        {
            var recipients =
                await _messagingService.GetPresenceRecipientsAsync(
                    memberId,
                    cancellationToken);

            // Avoid publishing an outdated presence state.

            if (IsMemberOnline(memberId) != isOnline)
            {
                return;
            }

            var groups = recipients
                .Select(MemberGroup)
                .Append(MemberGroup(memberId))
                .Distinct()
                .ToList();

            await Clients.Groups(groups)
                .SendAsync(
                    "PresenceChanged",
                    new
                    {
                        memberId,
                        isOnline
                    },
                    cancellationToken);
        }

        // ==========================================
        // GET AUTHORIZED ONLINE FRIENDS
        // ==========================================

        public async Task<List<int>> GetOnlineFriends()
        {
            int memberId = GetVerifiedMemberId();

            var authorizedFriends =
                await _messagingService.GetPresenceRecipientsAsync(
                    memberId,
                    Context.ConnectionAborted);

            lock (PresenceLock)
            {
                return authorizedFriends
                    .Where(id =>
                        OnlineMembers.TryGetValue(
                            id,
                            out var connections) &&
                        connections.Count > 0)
                    .ToList();
            }
        }

        // ==========================================
        // PRIVATE TYPING INDICATOR
        // ==========================================

        public async Task SetTyping(
            int conversationId,
            bool isTyping)
        {
            int memberId = GetVerifiedMemberId();

            if (conversationId <= 0)
            {
                return;
            }

            // Limit typing notifications per connection.

            DateTime now = DateTime.UtcNow;

            if (Context.Items.TryGetValue(
                LastTypingKey,
                out var previousValue) &&
                previousValue is DateTime previousTime &&
                (now - previousTime).TotalMilliseconds < 500)
            {
                return;
            }

            Context.Items[LastTypingKey] = now;

            // Verify conversation membership, friendship,
            // confirmed accounts and blocking restrictions.

            var conversation =
                await _messagingService.GetConversationAsync(
                    memberId,
                    conversationId,
                    Context.ConnectionAborted);

            if (conversation == null)
            {
                return;
            }

            int targetMemberId =
                conversation.MemberOneId == memberId
                    ? conversation.MemberTwoId
                    : conversation.MemberOneId;

            if (targetMemberId <= 0 ||
                targetMemberId == memberId)
            {
                return;
            }

            // Notify only the authorized recipient.

            await Clients.Group(MemberGroup(targetMemberId))
                .SendAsync(
                    "TypingChanged",
                    new
                    {
                        conversationId,
                        memberId,
                        isTyping
                    },
                    Context.ConnectionAborted);
        }

        // ==========================================
        // MEMBER CONNECTION
        // ==========================================

        public override async Task OnConnectedAsync()
        {
            if (!int.TryParse(
                Context.User?.FindFirst("MemberId")?.Value,
                out int memberId) ||
                memberId <= 0)
            {
                Context.Abort();

                return;
            }

            bool verified =
                await _messagingService.IsVerifiedMemberAsync(
                    memberId,
                    Context.ConnectionAborted);

            if (!verified)
            {
                Context.Abort();

                return;
            }

            // Connect the member exclusively to their
            // authenticated private notification group.

            await Groups.AddToGroupAsync(
                Context.ConnectionId,
                MemberGroup(memberId),
                Context.ConnectionAborted);

            // Store the verified member identity.

            Context.Items[VerifiedMemberKey] = memberId;

            // Register this browser or device connection.

            bool becameOnline = RegisterConnection(
                memberId,
                Context.ConnectionId);

            try
            {
                if (becameOnline)
                {
                    await NotifyPresenceChangedAsync(
                        memberId,
                        true,
                        Context.ConnectionAborted);
                }

                await base.OnConnectedAsync();
            }
            catch
            {
                RemoveConnection(
                    memberId,
                    Context.ConnectionId);

                Context.Abort();

                throw;
            }
        }

        // ==========================================
        // MEMBER DISCONNECTION
        // ==========================================

        public override async Task OnDisconnectedAsync(
            Exception? exception)
        {
            try
            {
                if (Context.Items.TryGetValue(
                    VerifiedMemberKey,
                    out var value) &&
                    value is int memberId)
                {
                    bool becameOffline = RemoveConnection(
                        memberId,
                        Context.ConnectionId);

                    if (becameOffline)
                    {
                        await NotifyPresenceChangedAsync(
                            memberId,
                            false);
                    }
                }
            }
            finally
            {
                await base.OnDisconnectedAsync(exception);
            }
        }
    }
}
