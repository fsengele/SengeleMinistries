
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SengeleMinistries.Services;
using System.Globalization;
using System.Collections.Generic;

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
                    await Clients.Group(MemberGroup(memberId))
                        .SendAsync(
                            "PresenceChanged",
                            new
                            {
                                memberId,
                                isOnline = true
                            },
                            Context.ConnectionAborted);
                }

                await base.OnConnectedAsync();
            }
            catch
            {
                RemoveConnection(
                    memberId,
                    Context.ConnectionId);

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
                        await Clients.Group(MemberGroup(memberId))
                            .SendAsync(
                                "PresenceChanged",
                                new
                                {
                                    memberId,
                                    isOnline = false
                                });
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
