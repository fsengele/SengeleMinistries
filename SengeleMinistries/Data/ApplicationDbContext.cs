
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
        public DbSet<WeeklyBlessingDelivery> WeeklyBlessingDeliveries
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

            // ==========================================
            // AI INSPIRATION CONTEXT FILTER INDEX
            // ==========================================

            modelBuilder.Entity<InspirationMessage>()
                .HasIndex(m => new
                {
                    m.Language,
                    m.Context,
                    m.IsPublished,
                    m.IsApproved,
                    m.PublishedAt
                });
        }
    }
}
