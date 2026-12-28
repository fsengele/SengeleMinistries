using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Data;

namespace SengeleMinistries.Services
{
    public class CommunityMessagingService
    {
        private readonly ApplicationDbContext _db;

        public CommunityMessagingService(ApplicationDbContext db)
        {
            _db = db;
        }

        // ==========================================
        // CONVERSATION SUMMARY
        // ==========================================

        public record ConversationSummary(
            int Id,
            int OtherMemberId,
            string DisplayName,
            string? ProfileImageUrl,
            string? LastMessage,
            DateTime? LastMessageAtUtc,
            int UnreadCount);

        public record MessageItem(
            int Id,
            int ConversationId,
            int SenderMemberId,
            string Content,
            DateTime CreatedAtUtc,
            DateTime? ReadAtUtc);

        // ==========================================
        // VERIFIED COMMUNITY MEMBER
        // ==========================================

        public async Task<bool> IsVerifiedMemberAsync(
            int memberId,
            CancellationToken cancellationToken = default)
        {
            return await _db.CommunityProfiles
                .AsNoTracking()
                .AnyAsync(
                    p => p.MemberId == memberId &&
                         p.Member.EmailConfirmed,
                    cancellationToken);
        }

        // ==========================================
        // FRIENDSHIP AND BLOCK VALIDATION
        // ==========================================

        public async Task<bool> CanCommunicateAsync(
            int memberId,
            int targetMemberId,
            CancellationToken cancellationToken = default)
        {
            if (memberId <= 0 ||
                targetMemberId <= 0 ||
                memberId == targetMemberId)
            {
                return false;
            }

            int memberOneId = Math.Min(
                memberId,
                targetMemberId);

            int memberTwoId = Math.Max(
                memberId,
                targetMemberId);

            int verifiedMembers =
                await _db.CommunityProfiles
                    .AsNoTracking()
                    .CountAsync(
                        p =>
                            (p.MemberId == memberOneId ||
                             p.MemberId == memberTwoId)
                            &&
                            p.Member.EmailConfirmed,
                        cancellationToken);

            if (verifiedMembers != 2)
            {
                return false;
            }

            bool blocked = await _db.CommunityBlocks
                .AsNoTracking()
                .AnyAsync(
                    b =>
                        (b.BlockerMemberId == memberId &&
                         b.BlockedMemberId == targetMemberId)
                        ||
                        (b.BlockerMemberId == targetMemberId &&
                         b.BlockedMemberId == memberId),
                    cancellationToken);

            if (blocked)
            {
                return false;
            }

            return await _db.CommunityFriendships
                .AsNoTracking()
                .AnyAsync(
                    f => f.MemberOneId == memberOneId &&
                         f.MemberTwoId == memberTwoId &&
                         f.Status == "Accepted",
                    cancellationToken);
        }

        // ==========================================
        // AUTHORIZED PRESENCE RECIPIENTS
        // ==========================================

        public async Task<List<int>> GetPresenceRecipientsAsync(
            int memberId,
            CancellationToken cancellationToken = default)
        {
            if (memberId <= 0 ||
                !await IsVerifiedMemberAsync(memberId, cancellationToken))
            {
                return new List<int>();
            }

            var friendIds = _db.CommunityFriendships
                .AsNoTracking()
                .Where(f => f.Status == "Accepted" &&
                    (f.MemberOneId == memberId ||
                     f.MemberTwoId == memberId))
                .Select(f => f.MemberOneId == memberId
                    ? f.MemberTwoId
                    : f.MemberOneId);

            return await _db.CommunityProfiles
                .AsNoTracking()
                .Where(p => p.MemberId != memberId &&
                    p.Member.EmailConfirmed &&
                    friendIds.Contains(p.MemberId) &&
                    !_db.CommunityBlocks.Any(b =>
                        (b.BlockerMemberId == memberId &&
                         b.BlockedMemberId == p.MemberId) ||
                        (b.BlockerMemberId == p.MemberId &&
                         b.BlockedMemberId == memberId)))
                .Select(p => p.MemberId)
                .Distinct()
                .ToListAsync(cancellationToken);
        }

        // ==========================================
        // AUTHORIZED CONVERSATIONS
        // ==========================================

        private IQueryable<CommunityConversation>
            AllowedConversations(int memberId)
        {
            return _db.CommunityConversations
                .AsNoTracking()
                .Where(c =>
                    (c.MemberOneId == memberId ||
                     c.MemberTwoId == memberId)

                    && _db.CommunityProfiles.Any(p =>
                        p.MemberId == c.MemberOneId &&
                        p.Member.EmailConfirmed)

                    && _db.CommunityProfiles.Any(p =>
                        p.MemberId == c.MemberTwoId &&
                        p.Member.EmailConfirmed)

                    && _db.CommunityFriendships.Any(f =>
                        f.MemberOneId == c.MemberOneId &&
                        f.MemberTwoId == c.MemberTwoId &&
                        f.Status == "Accepted")

                    && !_db.CommunityBlocks.Any(b =>
                        (b.BlockerMemberId == c.MemberOneId &&
                         b.BlockedMemberId == c.MemberTwoId)
                        ||
                        (b.BlockerMemberId == c.MemberTwoId &&
                         b.BlockedMemberId == c.MemberOneId)));
        }

        // ==========================================
        // CREATE OR OPEN PRIVATE CONVERSATION
        // ==========================================

        public async Task<CommunityConversation?>
            GetOrCreateConversationAsync(
                int memberId,
                int targetMemberId,
                CancellationToken cancellationToken = default)
        {
            var strategy = _db.Database
                .CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();

                await using var transaction =
                    await _db.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable,
                        cancellationToken);

                if (!await CanCommunicateAsync(
                    memberId,
                    targetMemberId,
                    cancellationToken))
                {
                    return null;
                }

                int memberOneId = Math.Min(
                    memberId,
                    targetMemberId);

                int memberTwoId = Math.Max(
                    memberId,
                    targetMemberId);

                var conversation =
                    await _db.CommunityConversations
                        .FirstOrDefaultAsync(
                            c => c.MemberOneId == memberOneId &&
                                 c.MemberTwoId == memberTwoId,
                            cancellationToken);

                if (conversation != null)
                {
                    await transaction.CommitAsync(
                        cancellationToken);

                    return conversation;
                }

                conversation = new CommunityConversation
                {
                    MemberOneId = memberOneId,
                    MemberTwoId = memberTwoId,
                    CreatedAtUtc = DateTime.UtcNow
                };

                _db.CommunityConversations.Add(conversation);

                await _db.SaveChangesAsync(
                    cancellationToken);

                await transaction.CommitAsync(
                    cancellationToken);

                return conversation;
            });
        }

        // ==========================================
        // GET AUTHORIZED CONVERSATION
        // ==========================================

        public async Task<CommunityConversation?>
            GetConversationAsync(
                int memberId,
                int conversationId,
                CancellationToken cancellationToken = default)
        {
            return await AllowedConversations(memberId)
                .FirstOrDefaultAsync(
                    c => c.Id == conversationId,
                    cancellationToken);
        }

        // ==========================================
        // GET MEMBER INBOX
        // ==========================================

        public async Task<List<ConversationSummary>>
            GetInboxAsync(
                int memberId,
                CancellationToken cancellationToken = default)
        {
            // Sort and limit the authorized results in SQL.
            // Build the public record after materialization.
            var query =
                from conversation in AllowedConversations(memberId)
                join profile in _db.CommunityProfiles.AsNoTracking()
                    on (conversation.MemberOneId == memberId
                        ? conversation.MemberTwoId
                        : conversation.MemberOneId)
                    equals profile.MemberId

                orderby conversation.LastMessageAtUtc descending,
                        conversation.Id descending

                select new
                {
                    conversation.Id,
                    OtherMemberId = profile.MemberId,
                    profile.DisplayName,
                    profile.ProfileImageUrl,

                    LastMessage = _db.CommunityMessages
                        .Where(m =>
                            m.ConversationId == conversation.Id)
                        .OrderByDescending(m => m.Id)
                        .Select(m => m.Content)
                        .FirstOrDefault(),

                    conversation.LastMessageAtUtc,

                    UnreadCount = _db.CommunityMessages.Count(m =>
                        m.ConversationId == conversation.Id &&
                        m.SenderMemberId != memberId &&
                        m.ReadAtUtc == null)
                };

            var rows = await query
                .Take(100)
                .ToListAsync(cancellationToken);

            return rows
                .Select(c => new ConversationSummary(
                    c.Id,
                    c.OtherMemberId,
                    c.DisplayName,
                    c.ProfileImageUrl,
                    c.LastMessage,
                    c.LastMessageAtUtc,
                    c.UnreadCount))
                .ToList();
        }

        // ==========================================
        // GET PRIVATE MESSAGE HISTORY
        // ==========================================

        public async Task<List<MessageItem>?>
            GetMessagesAsync(
                int memberId,
                int conversationId,
                int? beforeMessageId = null,
                CancellationToken cancellationToken = default)
        {
            bool authorized =
                await AllowedConversations(memberId)
                    .AnyAsync(
                        c => c.Id == conversationId,
                        cancellationToken);

            if (!authorized)
            {
                return null;
            }

            var allowedIds = AllowedConversations(memberId)
                .Select(c => c.Id);

            var query = _db.CommunityMessages
                .AsNoTracking()
                .Where(m =>
                    m.ConversationId == conversationId &&
                    allowedIds.Contains(m.ConversationId));

            if (beforeMessageId.HasValue)
            {
                query = query.Where(
                    m => m.Id < beforeMessageId.Value);
            }

            var messages = await query
                .OrderByDescending(m => m.Id)
                .Take(50)
                .Select(m => new MessageItem(
                    m.Id,
                    m.ConversationId,
                    m.SenderMemberId,
                    m.Content,
                    m.CreatedAtUtc,
                    m.ReadAtUtc))
                .ToListAsync(cancellationToken);

            messages.Reverse();

            return messages;
        }

        // ==========================================
        // SEND PRIVATE MESSAGE
        // ==========================================

        public async Task<MessageItem?> SendMessageAsync(
            int memberId,
            int conversationId,
            string? content,
            CancellationToken cancellationToken = default)
        {
            content = content?.Trim();

            if (string.IsNullOrWhiteSpace(content) ||
                content.Length > 4000)
            {
                return null;
            }

            var strategy = _db.Database
                .CreateExecutionStrategy();

            return await strategy.ExecuteAsync(async () =>
            {
                _db.ChangeTracker.Clear();

                await using var transaction =
                    await _db.Database.BeginTransactionAsync(
                        IsolationLevel.Serializable,
                        cancellationToken);

                bool authorized =
                    await AllowedConversations(memberId)
                        .AnyAsync(
                            c => c.Id == conversationId,
                            cancellationToken);

                if (!authorized)
                {
                    return null;
                }

                var conversation =
                    await _db.CommunityConversations
                        .FirstOrDefaultAsync(
                            c => c.Id == conversationId,
                            cancellationToken);

                if (conversation == null)
                {
                    return null;
                }

                // ==========================================
                // MESSAGE RATE LIMIT
                // ==========================================

                DateTime now = DateTime.UtcNow;

                DateTime since = now.AddMinutes(-1);

                int recentMessages =
                    await _db.CommunityMessages.CountAsync(
                        m => m.SenderMemberId == memberId &&
                             m.CreatedAtUtc >= since,
                        cancellationToken);

                if (recentMessages >= 30)
                {
                    return null;
                }

                // ==========================================
                // SAVE MESSAGE
                // ==========================================

                var message = new CommunityMessage
                {
                    ConversationId = conversationId,

                    SenderMemberId = memberId,

                    Content = content,

                    CreatedAtUtc = now,

                    ReadAtUtc = null
                };

                _db.CommunityMessages.Add(message);

                conversation.LastMessageAtUtc = now;

                await _db.SaveChangesAsync(
                    cancellationToken);

                await transaction.CommitAsync(
                    cancellationToken);

                return new MessageItem(
                    message.Id,
                    message.ConversationId,
                    message.SenderMemberId,
                    message.Content,
                    message.CreatedAtUtc,
                    message.ReadAtUtc);
            });
        }

        // ==========================================
        // MARK RECEIVED MESSAGES AS READ
        // ==========================================

        public async Task<int> MarkAsReadAsync(
            int memberId,
            int conversationId,
            int throughMessageId,
            CancellationToken cancellationToken = default)
        {
            if (throughMessageId <= 0)
            {
                return 0;
            }

            DateTime now = DateTime.UtcNow;

            var allowedIds = AllowedConversations(memberId)
                .Select(c => c.Id);

            return await _db.CommunityMessages
                .Where(m =>
                    m.ConversationId == conversationId &&
                    m.SenderMemberId != memberId &&
                    m.Id <= throughMessageId &&
                    m.ReadAtUtc == null &&
                    allowedIds.Contains(m.ConversationId))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(
                        m => m.ReadAtUtc,
                        (DateTime?)now),
                    cancellationToken);
        }

        // ==========================================
        // TOTAL UNREAD MESSAGES
        // ==========================================

        public async Task<int> GetUnreadCountAsync(
            int memberId,
            CancellationToken cancellationToken = default)
        {
            var allowedIds = AllowedConversations(memberId)
                .Select(c => c.Id);

            return await _db.CommunityMessages
                .AsNoTracking()
                .CountAsync(
                    m => m.SenderMemberId != memberId &&
                         m.ReadAtUtc == null &&
                         allowedIds.Contains(m.ConversationId),
                    cancellationToken);
        }
    }
}
