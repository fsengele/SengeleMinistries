using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SengeleMinistries.Data;
using System.Threading.Channels;

namespace SengeleMinistries.Services
{
    // Only identifiers are queued. Never store private message text.
    internal sealed record CommunityPushWorkItem(
        int SenderMemberId,
        int RecipientMemberId,
        int ConversationId,
        int MessageId,
        DateTime QueuedAtUtc);

    // ==========================================
    // NON-BLOCKING NOTIFICATION QUEUE
    // ==========================================

    public sealed class CommunityPushQueue
    {
        private readonly Channel<CommunityPushWorkItem> _channel =
            Channel.CreateBounded<CommunityPushWorkItem>(
                new BoundedChannelOptions(512)
                {
                    FullMode = BoundedChannelFullMode.Wait,
                    SingleReader = true,
                    SingleWriter = false,
                    AllowSynchronousContinuations = false
                });

        public bool TryEnqueue(
            int senderMemberId,
            int recipientMemberId,
            int conversationId,
            int messageId)
        {
            if (senderMemberId <= 0 ||
                recipientMemberId <= 0 ||
                senderMemberId == recipientMemberId ||
                conversationId <= 0 ||
                messageId <= 0)
            {
                return false;
            }

            // Never wait for queue capacity during an HTTP request.
            return _channel.Writer.TryWrite(
                new CommunityPushWorkItem(
                    senderMemberId,
                    recipientMemberId,
                    conversationId,
                    messageId,
                    DateTime.UtcNow));
        }

        internal IAsyncEnumerable<CommunityPushWorkItem> ReadAllAsync(
            CancellationToken cancellationToken)
        {
            return _channel.Reader.ReadAllAsync(cancellationToken);
        }
    }

    // ==========================================
    // BACKGROUND WEB PUSH DELIVERY
    // ==========================================

    public sealed class CommunityPushBackgroundService : BackgroundService
    {
        private readonly CommunityPushQueue _queue;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly ILogger<CommunityPushBackgroundService> _logger;

        public CommunityPushBackgroundService(
            CommunityPushQueue queue,
            IServiceScopeFactory scopeFactory,
            ILogger<CommunityPushBackgroundService> logger)
        {
            _queue = queue;
            _scopeFactory = scopeFactory;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            try
            {
                await foreach (
                    var item in _queue.ReadAllAsync(stoppingToken))
                {
                    stoppingToken.ThrowIfCancellationRequested();

                    // Avoid delivering stale notifications.
                    if (DateTime.UtcNow - item.QueuedAtUtc >
                        TimeSpan.FromMinutes(5))
                    {
                        continue;
                    }

                    try
                    {
                        using var timeout =
                            CancellationTokenSource.CreateLinkedTokenSource(
                                stoppingToken);

                        timeout.CancelAfter(TimeSpan.FromMinutes(2));

                        await DeliverAsync(item, timeout.Token);
                    }
                    catch (OperationCanceledException)
                        when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // Notification failure must never affect saved messages.
                        // Do not log message content, device keys or endpoints.
                        _logger.LogWarning(
                            "Community push background delivery failed ({ErrorType}).",
                            ex.GetType().Name);
                    }
                }
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                // Normal application shutdown.
            }
        }

        private async Task DeliverAsync(
            CommunityPushWorkItem item,
            CancellationToken cancellationToken)
        {
            // A fresh scope owns all services and their database context.
            await using var scope = _scopeFactory.CreateAsyncScope();

            var pushService = scope.ServiceProvider
                .GetRequiredService<CommunityPushService>();

            if (!pushService.IsEnabled)
            {
                return;
            }

            var messagingService = scope.ServiceProvider
                .GetRequiredService<CommunityMessagingService>();

            // Recheck verified accounts, friendship and blocks.
            var conversation = await messagingService.GetConversationAsync(
                item.RecipientMemberId,
                item.ConversationId,
                cancellationToken);

            if (conversation == null ||
                conversation.MemberOneId != Math.Min(
                    item.SenderMemberId, item.RecipientMemberId) ||
                conversation.MemberTwoId != Math.Max(
                    item.SenderMemberId, item.RecipientMemberId))
            {
                return;
            }

            var db = scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>();

            // Skip messages already read or removed.
            bool isUnread = await db.CommunityMessages
                .AsNoTracking()
                .AnyAsync(
                    m => m.Id == item.MessageId &&
                         m.ConversationId == item.ConversationId &&
                         m.SenderMemberId == item.SenderMemberId &&
                         m.ReadAtUtc == null,
                    cancellationToken);

            if (!isUnread)
            {
                return;
            }

            await pushService.SendMessageNotificationAsync(
                item.RecipientMemberId,
                item.ConversationId,
                cancellationToken);
        }
    }
}

