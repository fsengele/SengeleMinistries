using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using SengeleMinistries.Hubs;
using SengeleMinistries.Services;
using System.Globalization;

namespace SengeleMinistries.Controllers
{
    [Authorize]
    [Route("Community/Messenger")]
    [ResponseCache(
        NoStore = true,
        Location = ResponseCacheLocation.None)]
    public class CommunityMessagingController : Controller
    {
        private readonly CommunityMessagingService _messagingService;

        private readonly IHubContext<CommunityMessagingHub> _hubContext;

        private readonly CommunityPushQueue _pushQueue;

        private readonly ILogger<CommunityMessagingController> _logger;

        public CommunityMessagingController(
            CommunityMessagingService messagingService,
            IHubContext<CommunityMessagingHub> hubContext,
            CommunityPushQueue pushQueue,
            ILogger<CommunityMessagingController> logger)
        {
            _messagingService = messagingService;
            _hubContext = hubContext;
            _pushQueue = pushQueue;
            _logger = logger;
        }

        // ==========================================
        // LANGUAGE
        // ==========================================

        private static string T(string en, string fr)
        {
            return CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr"
                ? fr
                : en;
        }

        // ==========================================
        // AUTHENTICATED MEMBER SECURITY
        // ==========================================

        private async Task<int?> GetMemberIdAsync(
            CancellationToken cancellationToken)
        {
            if (!int.TryParse(
                User.FindFirst("MemberId")?.Value,
                out int memberId) ||
                memberId <= 0)
            {
                return null;
            }

            bool verified =
                await _messagingService.IsVerifiedMemberAsync(
                    memberId,
                    cancellationToken);

            return verified ? memberId : null;
        }

        // ==========================================
        // SENGELE MESSENGER MAIN PAGE
        // ==========================================

        [HttpGet("")]
        [HttpGet("Index")]
        public async Task<IActionResult> Index(
            int? conversationId,
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return RedirectToAction(
                    "Index",
                    "Community");
            }

            if (conversationId.HasValue)
            {
                var conversation =
                    await _messagingService.GetConversationAsync(
                        memberId.Value,
                        conversationId.Value,
                        cancellationToken);

                if (conversation == null)
                {
                    conversationId = null;
                }
            }

            ViewData["MemberId"] = memberId.Value;

            ViewData["ConversationId"] = conversationId;

            return View();
        }

        // ==========================================
        // START OR OPEN PRIVATE CONVERSATION
        // ==========================================

        [HttpPost("Open")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Open(
            int targetMemberId,
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            var conversation =
                await _messagingService
                    .GetOrCreateConversationAsync(
                        memberId.Value,
                        targetMemberId,
                        cancellationToken);

            if (conversation == null)
            {
                TempData["FriendshipMessage"] = T(
                    "You cannot start a conversation with this member.",
                    "Vous ne pouvez pas démarrer une conversation avec ce membre.");

                return RedirectToAction(
                    "Index",
                    "CommunityFriendship");
            }

            return RedirectToAction(
                nameof(Index),
                new
                {
                    conversationId = conversation.Id
                });
        }

        // ==========================================
        // OPEN CONVERSATION WITHOUT PAGE NAVIGATION
        // ==========================================

        [HttpPost("OpenConversation")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(8192)]
        public async Task<IActionResult> OpenConversation(
            int targetMemberId,
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return StatusCode(403, new
                {
                    success = false,
                    message = T(
                        "Please join the community first.",
                        "Veuillez d'abord rejoindre la communauté.")
                });
            }

            if (targetMemberId <= 0 ||
                targetMemberId == memberId.Value)
            {
                return BadRequest(new
                {
                    success = false,
                    message = T(
                        "Invalid conversation recipient.",
                        "Destinataire de conversation invalide.")
                });
            }

            // Reuse the existing friendship and block checks.
            var conversation = await _messagingService
                .GetOrCreateConversationAsync(
                    memberId.Value,
                    targetMemberId,
                    cancellationToken);

            if (conversation == null)
            {
                return NotFound(new
                {
                    success = false,
                    message = T(
                        "This conversation is unavailable.",
                        "Cette conversation est indisponible.")
                });
            }

            return Json(new
            {
                success = true,
                conversationId = conversation.Id,
                otherMemberId = targetMemberId
            });
        }

        // ==========================================
        // LOAD MEMBER CONVERSATIONS
        // ==========================================

        [HttpGet("Inbox")]
        public async Task<IActionResult> Inbox(
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            var conversations =
                await _messagingService.GetInboxAsync(
                    memberId.Value,
                    cancellationToken);

            return Json(new
            {
                success = true,

                memberId = memberId.Value,

                conversations
            });
        }

        // ==========================================
        // LOAD CONVERSATION MESSAGE HISTORY
        // ==========================================

        [HttpGet("Messages")]
        public async Task<IActionResult> Messages(
            int conversationId,
            int? beforeMessageId,
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            var messages =
                await _messagingService.GetMessagesAsync(
                    memberId.Value,
                    conversationId,
                    beforeMessageId,
                    cancellationToken);

            if (messages == null)
            {
                return NotFound(new
                {
                    success = false,

                    message = T(
                        "This conversation is unavailable.",
                        "Cette conversation est indisponible.")
                });
            }

            return Json(new
            {
                success = true,

                conversationId,

                messages
            });
        }

        // ==========================================
        // SEND PRIVATE MESSAGE
        // ==========================================

        [HttpPost("Send")]
        [ValidateAntiForgeryToken]
        [RequestSizeLimit(32768)]
        public async Task<IActionResult> Send(
            int conversationId,
            string? content,
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            content = content?.Trim();

            if (string.IsNullOrWhiteSpace(content) ||
                content.Length > 4000)
            {
                return BadRequest(new
                {
                    success = false,

                    message = T(
                        "Please enter a message of 1 to 4000 characters.",
                        "Veuillez saisir un message de 1 à 4000 caractères.")
                });
            }

            var conversation =
                await _messagingService.GetConversationAsync(
                    memberId.Value,
                    conversationId,
                    cancellationToken);

            if (conversation == null)
            {
                return NotFound(new
                {
                    success = false,

                    message = T(
                        "This conversation is unavailable.",
                        "Cette conversation est indisponible.")
                });
            }

            var message =
                await _messagingService.SendMessageAsync(
                    memberId.Value,
                    conversationId,
                    content,
                    cancellationToken);

            if (message == null)
            {
                return BadRequest(new
                {
                    success = false,

                    message = T(
                        "The message could not be sent. Please try again later.",
                        "Le message n'a pas pu être envoyé. Veuillez réessayer plus tard.")
                });
            }

            // ==========================================
            // REAL-TIME NOTIFICATIONS
            // ==========================================

            int recipientMemberId =
                conversation.MemberOneId == memberId.Value
                    ? conversation.MemberTwoId
                    : conversation.MemberOneId;

            // Keep the full-page messenger compatible and notify
            // the recipient's authenticated sessions of a new message.
            await Task.WhenAll(
                NotifyConversationAsync(
                    conversation.MemberOneId,
                    conversation.MemberTwoId),
                NotifyIncomingMessageAsync(
                    recipientMemberId,
                    conversation.Id,
                    message.Id));

            // ==========================================
            // BACKGROUND WEB PUSH NOTIFICATION
            // ==========================================

            // The message is already saved. Queue only its identifiers.
            // Never wait for a browser push provider in this HTTP request.
            if (!_pushQueue.TryEnqueue(
                    senderMemberId: message.SenderMemberId,
                    recipientMemberId: recipientMemberId,
                    conversationId: message.ConversationId,
                    messageId: message.Id))
            {
                // A full or unavailable queue must not cause a saved
                // message to be reported as a failed send.
                _logger.LogWarning(
                    "Community push notification could not be queued.");
            }

            return Json(new
            {
                success = true,

                message
            });
        }

        // ==========================================
        // MARK MESSAGES AS READ
        // ==========================================

        [HttpPost("Read")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Read(
            int conversationId,
            int throughMessageId,
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            var conversation =
                await _messagingService.GetConversationAsync(
                    memberId.Value,
                    conversationId,
                    cancellationToken);

            if (conversation == null)
            {
                return NotFound(new
                {
                    success = false
                });
            }

            if (throughMessageId <= 0)
            {
                return BadRequest(new
                {
                    success = false
                });
            }

            int updated =
                await _messagingService.MarkAsReadAsync(
                    memberId.Value,
                    conversationId,
                    throughMessageId,
                    cancellationToken);

            if (updated > 0)
            {
                await NotifyConversationAsync(
                    conversation.MemberOneId,
                    conversation.MemberTwoId);
            }

            return Json(new
            {
                success = true,

                updated
            });
        }

        // ==========================================
        // UNREAD MESSAGE COUNTER
        // ==========================================

        [HttpGet("UnreadCount")]
        public async Task<IActionResult> UnreadCount(
            CancellationToken cancellationToken)
        {
            int? memberId = await GetMemberIdAsync(
                cancellationToken);

            if (!memberId.HasValue)
            {
                return Forbid();
            }

            int count =
                await _messagingService.GetUnreadCountAsync(
                    memberId.Value,
                    cancellationToken);

            return Json(new
            {
                success = true,

                count
            });
        }

        // ==========================================
        // GLOBAL MESSENGER INCOMING MESSAGE EVENT
        // ==========================================

        private async Task NotifyIncomingMessageAsync(
            int recipientMemberId,
            int conversationId,
            int messageId)
        {
            try
            {
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromSeconds(3));

                // Only identifiers are sent to the recipient.
                // Content must be fetched through authorized endpoints.
                await _hubContext.Clients
                    .Group(CommunityMessagingHub.MemberGroup(
                        recipientMemberId))
                    .SendAsync(
                        "IncomingMessage",
                        new
                        {
                            conversationId,
                            messageId
                        },
                        cancellationToken: timeout.Token);
            }
            catch (Exception ex)
            {
                // Do not turn a saved message into a failed send
                // merely because a live notification failed.
                _logger.LogWarning(
                    "Global messenger notification failed. Error type: {ErrorType}",
                    ex.GetType().Name);
            }
        }

        // ==========================================
        // PRIVATE SIGNALR NOTIFICATION
        // ==========================================

        private async Task NotifyConversationAsync(
            int memberOneId,
            int memberTwoId)
        {
            try
            {
                using var timeout =
                    new CancellationTokenSource(
                        TimeSpan.FromSeconds(3));

                string[] groups =
                {
                    CommunityMessagingHub.MemberGroup(
                        memberOneId),

                    CommunityMessagingHub.MemberGroup(
                        memberTwoId)
                };

                // Only a refresh notification is sent.
                // Private message content remains protected
                // by the authorized messaging endpoints.

                await _hubContext.Clients
                    .Groups(groups)
                    .SendAsync(
                        "InboxChanged",
                        cancellationToken: timeout.Token);
            }
            catch (Exception ex)
            {
                // A notification failure must not cause
                // an already saved message to be sent again.

                _logger.LogWarning(
                    "Community messaging notification failed. Error type: {ErrorType}",
                    ex.GetType().Name);
            }
        }
    }
}
