using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using SengeleMinistries.Services;
using System.Globalization;

namespace SengeleMinistries.Hubs
{
    [Authorize]
    public class CommunityMessagingHub : Hub
    {
        private readonly CommunityMessagingService _messagingService;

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

            await base.OnConnectedAsync();
        }

        // ==========================================
        // MEMBER DISCONNECTION
        // ==========================================

        public override async Task OnDisconnectedAsync(
            Exception? exception)
        {
            await base.OnDisconnectedAsync(exception);
        }
    }
}