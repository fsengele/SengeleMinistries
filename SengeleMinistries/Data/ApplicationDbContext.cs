using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Models;

namespace SengeleMinistries.Data
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(
            DbContextOptions<ApplicationDbContext> options)
            : base(options)
        {
        }

        public DbSet<ContactMessage> ContactMessages { get; set; } = null!;

        public DbSet<VolunteerApplication> VolunteerApplications { get; set; } = null!;

        public DbSet<Member> Members { get; set; } = null!;

        public DbSet<Product> Products { get; set; } = null!;

        public DbSet<Order> Orders { get; set; } = null!;

        public DbSet<OrderItem> OrderItems { get; set; } = null!;

        public DbSet<ShoppingCartItem> ShoppingCartItems { get; set; } = null!;

        public DbSet<PrayerRequest> PrayerRequests { get; set; } = null!;

        public DbSet<InspirationMessage> InspirationMessages { get; set; } = null!;

        public DbSet<WeeklyBlessingDelivery> WeeklyBlessingDeliveries { get; set; } = null!;

        // ==========================================
        // SENGELE GLOBAL COMMUNITY
        // ==========================================

        public DbSet<CommunityProfile> CommunityProfiles { get; set; } = null!;

        public DbSet<CommunityFriendship> CommunityFriendships { get; set; } = null!;

        public DbSet<CommunityBlock> CommunityBlocks { get; set; } = null!;

        public DbSet<CommunityReport> CommunityReports { get; set; } = null!;

        // ==========================================
        // SENGELE MESSENGER
        // ==========================================

        public DbSet<CommunityConversation> CommunityConversations { get; set; } = null!;

        public DbSet<CommunityMessage> CommunityMessages { get; set; } = null!;

        // ==========================================
        // SENGELE MESSENGER PUSH NOTIFICATIONS
        // ==========================================

        public DbSet<CommunityPushSubscription> CommunityPushSubscriptions
        { get; set; } = null!;


        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // ==========================================
            // PRODUCT PRICE CONFIGURATION
            // ==========================================

            modelBuilder.Entity<Product>()
                .Property(p => p.Price)
                .HasPrecision(18, 2);

            modelBuilder.Entity<Product>()
                .Property(p => p.SalePrice)
                .HasPrecision(18, 2);

            // ==========================================
            // AFFILIATE PRODUCT UNIQUE INDEX
            // ==========================================

            modelBuilder.Entity<Product>()
                .HasIndex(p => new
                {
                    p.AffiliateProvider,
                    p.AdvertiserId,
                    p.ExternalProductId
                })
                .IsUnique()
                .HasFilter(
                    "[AffiliateProvider] IS NOT NULL AND " +
                    "[AdvertiserId] IS NOT NULL AND " +
                    "[ExternalProductId] IS NOT NULL");

            // ==========================================
            // AFFILIATE PRODUCT VARIANT GROUPING
            // ==========================================

            modelBuilder.Entity<Product>()
                .HasIndex(p => new
                {
                    p.AffiliateProvider,
                    p.AdvertiserId,
                    p.ExternalParentProductId
                })
                .HasFilter(
                    "[AffiliateProvider] IS NOT NULL AND " +
                    "[AdvertiserId] IS NOT NULL AND " +
                    "[ExternalParentProductId] IS NOT NULL");

            // ==========================================
            // PRODUCT AUDIENCE INDEX
            // ==========================================

            modelBuilder.Entity<Product>()
                .HasIndex(p => p.Audience);

            // ==========================================
            // PUBLIC SHOP FILTER INDEXES
            // ==========================================

            modelBuilder.Entity<Product>()
                .HasIndex(p => new
                {
                    p.IsPublished,
                    p.Category,
                    p.Audience
                });

            // ==========================================
            // AFFILIATE PARTNER FILTER INDEX
            // ==========================================

            modelBuilder.Entity<Product>()
                .HasIndex(p => new
                {
                    p.AffiliateProvider,
                    p.AdvertiserId,
                    p.Audience
                });

            // ==========================================
            // AI INSPIRATION PUBLIC MESSAGE INDEX
            // ==========================================

            modelBuilder.Entity<InspirationMessage>()
                .HasIndex(m => new
                {
                    m.Language,
                    m.IsPublished,
                    m.IsApproved,
                    m.PublishedAt
                });

            // ==========================================
            // AI INSPIRATION GENERATION HISTORY INDEX
            // ==========================================

            modelBuilder.Entity<InspirationMessage>()
                .HasIndex(m => new
                {
                    m.Language,
                    m.Category,
                    m.CreatedAt
                });

            // ==========================================
            // AI INSPIRATION CONTEXT CONFIGURATION
            // ==========================================

            modelBuilder.Entity<InspirationMessage>()
                .Property(m => m.Context)
                .HasMaxLength(50)
                .IsRequired()
                .HasDefaultValue("General");

            modelBuilder.Entity<InspirationMessage>()
                .HasIndex(m => new
                {
                    m.Language,
                    m.Context,
                    m.IsPublished,
                    m.IsApproved,
                    m.PublishedAt
                });

            // ==========================================
            // COMMUNITY PROFILE RELATIONSHIP
            // ==========================================

            modelBuilder.Entity<CommunityProfile>()
                .HasOne(p => p.Member)
                .WithOne()
                .HasForeignKey<CommunityProfile>(
                    p => p.MemberId)
                .OnDelete(DeleteBehavior.Cascade);

            // ==========================================
            // COMMUNITY GEOGRAPHIC SEARCH INDEX
            // ==========================================

            modelBuilder.Entity<CommunityProfile>()
                .HasIndex(p => new
                {
                    p.IsDiscoverable,
                    p.CountryCode,
                    p.State,
                    p.City
                });

            // ==========================================
            // COMMUNITY FRIENDSHIP RELATIONSHIPS
            // ==========================================

            modelBuilder.Entity<CommunityFriendship>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(f => f.MemberOneId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<CommunityFriendship>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(f => f.MemberTwoId)
                .OnDelete(DeleteBehavior.NoAction);

            // ==========================================
            // COMMUNITY FRIENDSHIP INDEXES
            // ==========================================

            modelBuilder.Entity<CommunityFriendship>()
                .HasIndex(f => new
                {
                    f.MemberOneId,
                    f.Status
                });

            modelBuilder.Entity<CommunityFriendship>()
                .HasIndex(f => new
                {
                    f.MemberTwoId,
                    f.Status
                });

            // ==========================================
            // COMMUNITY FRIENDSHIP VALIDATION
            // ==========================================

            modelBuilder.Entity<CommunityFriendship>()
                .ToTable(table =>
                {
                    table.HasCheckConstraint(
                        "CK_CommunityFriendship_MemberOrder",
                        "[MemberOneId] < [MemberTwoId]");

                    table.HasCheckConstraint(
                        "CK_CommunityFriendship_Requester",
                        "[RequestedByMemberId] = [MemberOneId] OR " +
                        "[RequestedByMemberId] = [MemberTwoId]");

                    table.HasCheckConstraint(
                        "CK_CommunityFriendship_Status",
                        "[Status] IN ('Pending', 'Accepted', 'Declined')");
                });

            // ==========================================
            // COMMUNITY BLOCK RELATIONSHIPS
            // ==========================================

            modelBuilder.Entity<CommunityBlock>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(b => b.BlockerMemberId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<CommunityBlock>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(b => b.BlockedMemberId)
                .OnDelete(DeleteBehavior.NoAction);

            // ==========================================
            // COMMUNITY BLOCK INDEXES
            // ==========================================

            modelBuilder.Entity<CommunityBlock>()
                .HasIndex(b => new
                {
                    b.BlockerMemberId,
                    b.BlockedMemberId
                })
                .IsUnique();

            modelBuilder.Entity<CommunityBlock>()
                .HasIndex(b => b.BlockedMemberId);

            modelBuilder.Entity<CommunityBlock>()
                .ToTable(table =>
                {
                    table.HasCheckConstraint(
                        "CK_CommunityBlock_DifferentMembers",
                        "[BlockerMemberId] <> [BlockedMemberId]");
                });

            // ==========================================
            // COMMUNITY REPORT RELATIONSHIPS
            // ==========================================

            modelBuilder.Entity<CommunityReport>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(r => r.ReporterMemberId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<CommunityReport>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(r => r.ReportedMemberId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<CommunityReport>()
                .HasOne<Member>()
                .WithMany()
                .HasForeignKey(r => r.ReviewedByMemberId)
                .OnDelete(DeleteBehavior.NoAction);

            // ==========================================
            // COMMUNITY REPORT INDEXES
            // ==========================================

            modelBuilder.Entity<CommunityReport>()
                .HasIndex(r => new
                {
                    r.Status,
                    r.CreatedAtUtc
                });

            modelBuilder.Entity<CommunityReport>()
                .HasIndex(r => new
                {
                    r.ReportedMemberId,
                    r.Status
                });

            modelBuilder.Entity<CommunityReport>()
                .HasIndex(r => new
                {
                    r.ReporterMemberId,
                    r.ReportedMemberId,
                    r.CreatedAtUtc
                });

            // ==========================================
            // COMMUNITY REPORT VALIDATION
            // ==========================================

            modelBuilder.Entity<CommunityReport>()
                .ToTable(table =>
                {
                    table.HasCheckConstraint(
                        "CK_CommunityReport_DifferentMembers",
                        "[ReporterMemberId] <> [ReportedMemberId]");

                    table.HasCheckConstraint(
                        "CK_CommunityReport_Status",
                        "[Status] IN ('Pending', 'UnderReview', 'Resolved', 'Dismissed')");
                });

            // ==========================================
            // SENGELE MESSENGER
            // CONVERSATION RELATIONSHIPS
            // ==========================================

            modelBuilder.Entity<CommunityConversation>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(c => c.MemberOneId)
                .OnDelete(DeleteBehavior.NoAction);

            modelBuilder.Entity<CommunityConversation>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(c => c.MemberTwoId)
                .OnDelete(DeleteBehavior.NoAction);

            // ==========================================
            // UNIQUE PRIVATE CONVERSATION
            // ==========================================

            modelBuilder.Entity<CommunityConversation>()
                .HasIndex(c => new
                {
                    c.MemberOneId,
                    c.MemberTwoId
                })
                .IsUnique();

            // ==========================================
            // CONVERSATION SEARCH INDEXES
            // ==========================================

            modelBuilder.Entity<CommunityConversation>()
                .HasIndex(c => new
                {
                    c.MemberOneId,
                    c.LastMessageAtUtc
                });

            modelBuilder.Entity<CommunityConversation>()
                .HasIndex(c => new
                {
                    c.MemberTwoId,
                    c.LastMessageAtUtc
                });

            // ==========================================
            // CONVERSATION VALIDATION
            // ==========================================

            modelBuilder.Entity<CommunityConversation>()
                .ToTable(table =>
                {
                    table.HasCheckConstraint(
                        "CK_CommunityConversation_MemberOrder",
                        "[MemberOneId] < [MemberTwoId]");
                });

            // ==========================================
            // COMMUNITY MESSAGE RELATIONSHIPS
            // ==========================================

            modelBuilder.Entity<CommunityMessage>()
                .HasOne(m => m.Conversation)
                .WithMany()
                .HasForeignKey(m => m.ConversationId)
                .OnDelete(DeleteBehavior.Cascade);

            modelBuilder.Entity<CommunityMessage>()
                .HasOne<CommunityProfile>()
                .WithMany()
                .HasForeignKey(m => m.SenderMemberId)
                .OnDelete(DeleteBehavior.NoAction);

            // ==========================================
            // MESSAGE HISTORY INDEX
            // ==========================================

            modelBuilder.Entity<CommunityMessage>()
                .HasIndex(m => new
                {
                    m.ConversationId,
                    m.CreatedAtUtc,
                    m.Id
                });

            // ==========================================
            // UNREAD MESSAGE INDEX
            // ==========================================

            modelBuilder.Entity<CommunityMessage>()
                .HasIndex(m => new
                {
                    m.ConversationId,
                    m.ReadAtUtc,
                    m.SenderMemberId
                });

            // ==========================================
            // MESSAGE CONTENT CONFIGURATION
            // ==========================================

            modelBuilder.Entity<CommunityMessage>()
                .Property(m => m.Content)
                .HasMaxLength(4000)
                .IsRequired();

            // ==========================================
            // COMMUNITY PUSH SUBSCRIPTION RELATIONSHIP
            // ==========================================

            modelBuilder.Entity<CommunityPushSubscription>()
                .HasOne(s => s.Profile)
                .WithMany()
                .HasForeignKey(s => s.MemberId)
                .OnDelete(DeleteBehavior.Cascade);

            // ==========================================
            // UNIQUE PUSH ENDPOINT
            // ==========================================

            modelBuilder.Entity<CommunityPushSubscription>()
                .Property(s => s.EndpointHash)
                .HasMaxLength(64)
                .IsUnicode(false)
                .IsRequired();

            modelBuilder.Entity<CommunityPushSubscription>()
                .HasIndex(s => s.EndpointHash)
                .IsUnique();

            // ==========================================
            // ACTIVE SUBSCRIPTIONS BY MEMBER
            // ==========================================

            modelBuilder.Entity<CommunityPushSubscription>()
                .HasIndex(s => new
                {
                    s.MemberId,
                    s.IsEnabled,
                    s.ExpiresAtUtc
                });

            // ==========================================
            // SUPPORTED NOTIFICATION LANGUAGES
            // ==========================================

            modelBuilder.Entity<CommunityPushSubscription>()
                .Property(s => s.Language)
                .HasMaxLength(2)
                .IsUnicode(false)
                .IsRequired();

            modelBuilder.Entity<CommunityPushSubscription>()
                .ToTable(table =>
                {
                    table.HasCheckConstraint(
                        "CK_CommunityPushSubscription_Language",
                        "[Language] IN ('en', 'fr')");
                });
        }
    }
}