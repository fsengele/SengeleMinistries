using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SengeleMinistries.Services
{
    public class AwinProductService
    {
        private readonly ApplicationDbContext _context;
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AwinProductService> _logger;
        private readonly IndexNowService _indexNowService;

        private static readonly SemaphoreSlim ImportLock = new(1, 1);

        private const long MaxDownloadBytes = 100L * 1024 * 1024;
        private const long MaxCsvBytes = 256L * 1024 * 1024;
        private const int BatchSize = 500;

        public AwinProductService(
            ApplicationDbContext context,
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<AwinProductService> logger,
            IndexNowService indexNowService)
        {
            _context = context;
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
            _indexNowService = indexNowService;
        }

        private async Task SaveAndNotifyIndexNowAsync(
            CancellationToken cancellationToken)
        {
            _context.ChangeTracker.DetectChanges();

            var changedUrls = _context.ChangeTracker
                .Entries<Product>()
                .Where(entry =>
                    entry.State == EntityState.Modified &&
                    entry.Entity.IsPublished &&
                    entry.Properties.Any(property =>
                        property.IsModified &&
                        property.Metadata.Name != nameof(Product.UpdatedAt) &&
                        property.Metadata.Name != nameof(Product.LastSyncedAt)))
                .Select(entry =>
                    $"https://www.sengeleministries.com/Shop/Details/{entry.Entity.ProductId}")
                .Distinct()
                .ToList();

            await _context.SaveChangesAsync(cancellationToken);

            if (changedUrls.Count == 0)
            {
                return;
            }

            try
            {
                await _indexNowService.SubmitUrlsAsync(
                    changedUrls, cancellationToken);
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    "[AWIN] IndexNow notification failed: {ErrorType}",
                    ex.GetType().Name);
            }
        }

        // ==========================================
        // CONFIGURED PARTNERS
        // ==========================================

        private Dictionary<string, string> GetConfiguredFeeds()
        {
            var feeds = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);

            var originalFeed = _configuration["Awin:FeedUrl"];

            if (!string.IsNullOrWhiteSpace(originalFeed))
            {
                feeds["SimpleProject"] = originalFeed.Trim();
            }

            foreach (var feed in _configuration
                .GetSection("Awin:Feeds")
                .GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(feed.Value))
                {
                    feeds[feed.Key] = feed.Value.Trim();
                }
            }

            return feeds;
        }

        public List<string> GetConfiguredPartners()
        {
            return GetConfiguredFeeds()
                .Keys
                .OrderBy(x => x)
                .ToList();
        }

        // ==========================================
        // PUBLIC IMPORT METHODS
        // ==========================================

        public Task<int> ImportFullCatalogAsync(
            CancellationToken cancellationToken = default)
        {
            return ImportProductsAsync(
                int.MaxValue,
                cancellationToken);
        }

        public Task<int> ImportProductsAsync(
            int maxProducts = 5,
            CancellationToken cancellationToken = default)
        {
            return ImportSelectedProductsAsync(
                "All",
                "All",
                maxProducts,
                cancellationToken);
        }

        public Task<int> ImportPartnerAsync(
            string partnerName,
            int maxProducts = 5,
            CancellationToken cancellationToken = default)
        {
            return ImportSelectedProductsAsync(
                partnerName,
                "All",
                maxProducts,
                cancellationToken);
        }

        public async Task<int> ImportSelectedProductsAsync(
            string partnerName,
            string audience,
            int maxProducts = 5,
            CancellationToken cancellationToken = default)
        {
            if (maxProducts <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxProducts));
            }

            partnerName = string.IsNullOrWhiteSpace(partnerName)
                ? "All"
                : partnerName.Trim();

            audience = NormalizeAudience(audience);

            if (audience == "invalid")
            {
                throw new ArgumentException("Invalid audience.");
            }

            await ImportLock.WaitAsync(cancellationToken);

            try
            {
                var feeds = GetConfiguredFeeds();

                if (feeds.Count == 0)
                {
                    throw new InvalidOperationException(
                        "No Awin feeds are configured.");
                }

                if (!partnerName.Equals(
                    "All",
                    StringComparison.OrdinalIgnoreCase))
                {
                    if (!feeds.TryGetValue(
                        partnerName,
                        out var selectedUrl))
                    {
                        throw new InvalidOperationException(
                            "The selected partner is not configured.");
                    }

                    feeds = new Dictionary<string, string>(
                        StringComparer.OrdinalIgnoreCase)
                    {
                        [partnerName] = selectedUrl
                    };
                }

                int totalImported = 0;

                var failedFeeds = new List<string>();

                foreach (var feed in feeds)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        totalImported += await ImportSingleFeedAsync(
                            feed.Key,
                            feed.Value,
                            audience,
                            maxProducts,
                            cancellationToken);
                    }
                    catch (OperationCanceledException)
                        when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        failedFeeds.Add(feed.Key);

                        _logger.LogError(
                            "[AWIN] Partner {Partner} failed. Type: {Type}",
                            feed.Key,
                            ex.GetType().Name);
                    }
                }

                if (failedFeeds.Count > 0)
                {
                    throw new InvalidOperationException(
                        "One or more Awin feeds failed. " +
                        "Some products may already have been saved.");
                }

                return totalImported;
            }
            finally
            {
                ImportLock.Release();
            }
        }

        // ==========================================
        // INTERNAL FEED PRODUCT
        // ==========================================

        private sealed class FeedProduct
        {
            public string ExternalId { get; set; } = string.Empty;
            public string AdvertiserId { get; set; } = string.Empty;
            public string? AdvertiserName { get; set; }
            public string? ParentId { get; set; }
            public string GroupKey { get; set; } = string.Empty;
            public string Audience { get; set; } = "unknown";
            public string? Title { get; set; }
            public string? Description { get; set; }
            public string? ShortDescription { get; set; }
            public string? Category { get; set; }
            public string? Brand { get; set; }
            public string? AffiliateUrl { get; set; }
            public string? ImageUrl { get; set; }
            public List<string> AdditionalImages { get; set; } = new();
            public string Availability { get; set; } = "unknown";
            public decimal Price { get; set; }
            public decimal? SalePrice { get; set; }
            public string Currency { get; set; } = "USD";
            public bool HasValidOffer { get; set; }

            public bool IsDreamPairs => AdvertiserId == "76022";
        }

        // ==========================================
        // DOWNLOAD AND IMPORT FEED
        // ==========================================

        private async Task<int> ImportSingleFeedAsync(
            string partnerName,
            string feedUrl,
            string audience,
            int maxProducts,
            CancellationToken cancellationToken)
        {
            string stage = "Configuration";

            try
            {
                if (!Uri.TryCreate(
                    feedUrl,
                    UriKind.Absolute,
                    out var feedUri) ||
                    feedUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException(
                        "Awin feed URL must use HTTPS.");
                }

                // ==================================
                // DOWNLOAD
                // ==================================

                stage = "Download";

                using var timeoutSource =
                    CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken);

                timeoutSource.CancelAfter(
                    TimeSpan.FromMinutes(2));

                using var response =
                    await _httpClient.GetAsync(
                        feedUri,
                        HttpCompletionOption.ResponseHeadersRead,
                        timeoutSource.Token);

                response.EnsureSuccessStatusCode();

                if (response.Content.Headers.ContentLength >
                    MaxDownloadBytes)
                {
                    throw new InvalidDataException(
                        "Feed exceeds download limit.");
                }

                await using var responseStream =
                    await response.Content.ReadAsStreamAsync(
                        timeoutSource.Token);

                using var memoryStream = new MemoryStream();

                await CopyWithLimitAsync(
                    responseStream,
                    memoryStream,
                    MaxDownloadBytes,
                    timeoutSource.Token);

                if (memoryStream.Length == 0)
                {
                    throw new InvalidDataException(
                        "Empty Awin feed.");
                }

                memoryStream.Position = 0;

                // ==================================
                // GZIP DETECTION
                // ==================================

                stage = "Decompression";

                int firstByte = memoryStream.ReadByte();
                int secondByte = memoryStream.ReadByte();

                memoryStream.Position = 0;

                bool isGzip =
                    firstByte == 0x1F &&
                    secondByte == 0x8B;

                using var decompressedStream =
                    new MemoryStream();

                if (isGzip)
                {
                    using var gzipStream =
                        new GZipStream(
                            memoryStream,
                            CompressionMode.Decompress,
                            leaveOpen: true);

                    await CopyWithLimitAsync(
                        gzipStream,
                        decompressedStream,
                        MaxCsvBytes,
                        cancellationToken);

                    decompressedStream.Position = 0;
                }

                Stream csvStream = isGzip
                    ? decompressedStream
                    : memoryStream;

                using var reader = new StreamReader(csvStream);

                // ==================================
                // CSV CONFIGURATION
                // ==================================

                stage = "CSV Headers";

                var csvConfig =
                    new CsvConfiguration(
                        CultureInfo.InvariantCulture)
                    {
                        HasHeaderRecord = true,
                        Delimiter = ",",
                        TrimOptions = TrimOptions.Trim,
                        ExceptionMessagesContainRawData = false,

                        PrepareHeaderForMatch = args =>
                            args.Header.Trim().ToLowerInvariant()
                    };

                using var csv = new CsvReader(reader, csvConfig);

                if (!await csv.ReadAsync())
                {
                    throw new InvalidDataException("CSV is empty.");
                }

                csv.ReadHeader();

                var headers = new HashSet<string>(
                    (csv.HeaderRecord ?? Array.Empty<string>())
                        .Select(x => x.Trim()),
                    StringComparer.OrdinalIgnoreCase);

                bool isGoogleFormat =
                    headers.Contains("id") &&
                    headers.Contains("advertiser_id") &&
                    headers.Contains("title");

                bool isClassicFormat =
                    headers.Contains("aw_product_id") &&
                    headers.Contains("merchant_id") &&
                    headers.Contains("product_name");

                if (!isGoogleFormat && !isClassicFormat)
                {
                    throw new InvalidDataException(
                        "Unsupported Awin format.");
                }

                string[] requiredHeaders = isGoogleFormat
                    ? new[]
                    {
                        "id",
                        "advertiser_id",
                        "title",
                        "aw_deep_link",
                        "availability",
                        "price"
                    }
                    : new[]
                    {
                        "aw_product_id",
                        "merchant_id",
                        "product_name",
                        "aw_deep_link",
                        "search_price",
                        "currency",
                        "in_stock"
                    };

                if (requiredHeaders.Any(x => !headers.Contains(x)))
                {
                    throw new InvalidDataException(
                        "Required CSV columns are missing.");
                }

                string? ReadField(string name)
                {
                    return headers.Contains(name)
                        ? csv.GetField(
                            name.ToLowerInvariant())?.Trim()
                        : null;
                }

                // ==================================
                // READ AND GROUP ENTIRE FEED
                // ==================================

                stage = "Catalog Grouping";

                var feedProducts = new List<FeedProduct>();

                var processedIds =
                    new HashSet<(string, string)>();

                int rowsRead = 0;
                int skippedCount = 0;

                while (await csv.ReadAsync())
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    rowsRead++;

                    string? externalId = isGoogleFormat
                        ? ReadField("id")
                        : ReadField("aw_product_id");

                    string? advertiserId = isGoogleFormat
                        ? ReadField("advertiser_id")
                        : ReadField("merchant_id");

                    if (string.IsNullOrWhiteSpace(externalId) ||
                        string.IsNullOrWhiteSpace(advertiserId) ||
                        externalId.Length > 200 ||
                        advertiserId.Length > 100)
                    {
                        skippedCount++;
                        continue;
                    }

                    var identity = (
                        advertiserId.ToUpperInvariant(),
                        externalId.ToUpperInvariant()
                    );

                    if (!processedIds.Add(identity))
                    {
                        skippedCount++;
                        continue;
                    }

                    bool isDreamPairs = advertiserId == "76022";

                    string? title = isGoogleFormat
                        ? ReadField("title")
                        : ReadField("product_name");

                    string? description =
                        ReadField("description");

                    string? merchantUrl = FirstNonEmpty(
                        ReadField("merchant_deep_link"),
                        ReadField("link"));

                    string? parentId = FirstNonEmpty(
                        ReadField("parent_product_id"),
                        ReadField("item_group_id"));

                    if (parentId != null &&
                        (parentId.Length > 200 ||
                         parentId == "0" ||
                         parentId.Equals(
                             "null",
                             StringComparison.OrdinalIgnoreCase)))
                    {
                        parentId = null;
                    }

                    // ==================================
                    // PERMANENT DREAM PAIRS MODEL KEY
                    // ==================================

                    string? merchantModelKey =
                        GetMerchantModelKey(merchantUrl);

                    if (isDreamPairs &&
                        parentId == null &&
                        merchantModelKey != null)
                    {
                        parentId = "URL:" + Convert.ToHexString(
                            SHA256.HashData(
                                Encoding.UTF8.GetBytes(
                                    merchantModelKey
                                        .ToUpperInvariant())));
                    }

                    string? category = isGoogleFormat
                        ? FirstNonEmpty(
                            ReadField("google_product_category"),
                            ReadField("product_type"))
                        : FirstNonEmpty(
                            ReadField("merchant_product_category_path"),
                            ReadField("merchant_category"),
                            ReadField("category_name"));

                    string productAudience = "unknown";

                    if (isDreamPairs)
                    {
                        category = "Shoes & Accessories";

                        productAudience = DetectProductAudience(
                            FirstNonEmpty(
                                ReadField("Fashion:suitable_for"),
                                ReadField("suitable_for")),
                            ReadField("gender"),
                            title,
                            FirstNonEmpty(
                                ReadField("merchant_product_third_category"),
                                ReadField("category_name")),
                            FirstNonEmpty(
                                ReadField("merchant_product_second_category"),
                                ReadField("merchant_category")),
                            merchantUrl,
                            description);
                    }

                    string? imageUrl = isGoogleFormat
                        ? ReadField("image_link")
                        : FirstValidImage(
                            ReadField("merchant_image_url"),
                            ReadField("large_image"),
                            ReadField("aw_image_url"));

                    if (!IsValidUrl(imageUrl, 1000))
                    {
                        imageUrl = null;
                    }

                    string? affiliateUrl =
                        ReadField("aw_deep_link");

                    string availability = isGoogleFormat
                        ? NormalizeAvailability(
                            ReadField("availability"))
                        : NormalizeClassicAvailability(
                            ReadField("in_stock"),
                            ReadField("stock_status"),
                            ReadField("pre_order"),
                            ReadField("is_for_sale"));

                    decimal price = 0;
                    decimal? salePrice = null;
                    string currency = string.Empty;

                    bool validPrice;

                    if (isGoogleFormat)
                    {
                        validPrice = TryParsePrice(
                            ReadField("price"),
                            out price,
                            out currency);

                        if (validPrice &&
                            TryParsePrice(
                                ReadField("sale_price"),
                                out decimal parsedSalePrice,
                                out string saleCurrency) &&
                            saleCurrency == currency &&
                            parsedSalePrice < price)
                        {
                            salePrice = parsedSalePrice;
                        }
                    }
                    else
                    {
                        currency =
                            ReadField("currency")?.ToUpperInvariant()
                            ?? string.Empty;

                        validPrice = TryParseClassicPrice(
                            ReadField("search_price"),
                            currency,
                            out price);
                    }

                    bool validOffer =
                        availability == "in_stock" &&
                        validPrice &&
                        currency == "USD" &&
                        !string.IsNullOrWhiteSpace(title) &&
                        IsValidAwinLink(affiliateUrl);

                    string groupKey = isDreamPairs
                        ? parentId != null
                            ? "PARENT:" + parentId
                            : "PRODUCT:" + externalId
                        : "PRODUCT:" + externalId;

                    var item = new FeedProduct
                    {
                        ExternalId = externalId,

                        AdvertiserId = advertiserId,

                        AdvertiserName = isGoogleFormat
                            ? ReadField("advertiser_name")
                            : ReadField("merchant_name"),

                        ParentId = parentId,

                        GroupKey = groupKey,

                        Audience = productAudience,

                        Title = title,

                        Description = description,

                        ShortDescription = FirstNonEmpty(
                            ReadField("product_short_description"),
                            description),

                        Category = category,

                        Brand = isGoogleFormat
                            ? ReadField("brand")
                            : ReadField("brand_name"),

                        AffiliateUrl = affiliateUrl,

                        ImageUrl = imageUrl,

                        Availability = availability,

                        Price = price,

                        SalePrice = salePrice,

                        Currency = currency,

                        HasValidOffer = validOffer,

                        AdditionalImages = isGoogleFormat
                            ? ParseAdditionalImages(
                                ReadField("additional_image_link"),
                                imageUrl)
                            : SelectAdditionalImages(
                                imageUrl,
                                ReadField("large_image"),
                                ReadField("alternate_image"),
                                ReadField("alternate_image_two"),
                                ReadField("alternate_image_three"),
                                ReadField("alternate_image_four"))
                    };

                    feedProducts.Add(item);
                }

                if (feedProducts.Count == 0)
                {
                    throw new InvalidDataException(
                        "No valid product identities were found.");
                }

                // ==================================
                // EXISTING DATABASE PRODUCTS
                // ==================================

                stage = "Existing Products";

                var existingProducts =
                    await _context.Products
                        .AsNoTracking()
                        .Where(p =>
                            p.AffiliateProvider == "Awin" &&
                            p.AdvertiserId != null &&
                            p.ExternalProductId != null)
                        .Select(p => new
                        {
                            p.ProductId,
                            p.AdvertiserId,
                            p.ExternalProductId,
                            p.ExternalParentProductId,
                            p.IsPublished
                        })
                        .ToListAsync(cancellationToken);

                var productLookup =
                    existingProducts.ToDictionary(
                        p => (
                            p.AdvertiserId!.ToUpperInvariant(),
                            p.ExternalProductId!.ToUpperInvariant()
                        ),
                        p => p);

                var parentLookup =
                    existingProducts
                        .Where(p =>
                            !string.IsNullOrWhiteSpace(
                                p.ExternalParentProductId))
                        .ToLookup(p => (
                            p.AdvertiserId!.ToUpperInvariant(),
                            p.ExternalParentProductId!
                                .ToUpperInvariant()
                        ));

                var occupiedExternalIds =
                    existingProducts.ToDictionary(
                        p => (
                            p.AdvertiserId!.ToUpperInvariant(),
                            p.ExternalProductId!.ToUpperInvariant()
                        ),
                        p => p.ProductId);

                // ==================================
                // PERMANENT MODEL GROUPING
                // ==================================

                var groups = feedProducts
                    .GroupBy(p => (
                        p.AdvertiserId.ToUpperInvariant(),
                        p.GroupKey.ToUpperInvariant()
                    ))
                    .ToList();

                var updatedProductIds = new HashSet<int>();

                int importedCount = 0;
                int createdCount = 0;
                int updatedCount = 0;
                int unavailableCount = 0;
                int audienceSkippedCount = 0;
                int variantSkippedCount = 0;
                int existingDuplicateCount = 0;
                int pendingChanges = 0;

                var syncTime = DateTime.UtcNow;

                stage = "Product Processing";

                foreach (var group in groups)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var variants = group.ToList();

                    var first = variants[0];

                    variantSkippedCount += variants.Count - 1;

                    // ==================================
                    // MODEL AUDIENCE
                    // ==================================

                    var knownAudiences = variants
                        .Select(v => v.Audience)
                        .Where(v => v != "unknown")
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    string modelAudience =
                        knownAudiences.Count == 1
                            ? knownAudiences[0]
                            : "unknown";

                    if (first.IsDreamPairs &&
                        audience != "all" &&
                        modelAudience != audience)
                    {
                        audienceSkippedCount++;
                        continue;
                    }

                    // ==================================
                    // MATCH EXISTING PRODUCTS
                    // ==================================

                    var matches = existingProducts
                        .Take(0)
                        .ToList();

                    foreach (var variant in variants)
                    {
                        var identity = (
                            variant.AdvertiserId.ToUpperInvariant(),
                            variant.ExternalId.ToUpperInvariant()
                        );

                        if (productLookup.TryGetValue(
                            identity,
                            out var match))
                        {
                            matches.Add(match);
                        }
                    }

                    if (first.IsDreamPairs &&
                        !string.IsNullOrWhiteSpace(first.ParentId))
                    {
                        matches.AddRange(
                            parentLookup[(
                                first.AdvertiserId.ToUpperInvariant(),
                                first.ParentId.ToUpperInvariant()
                            )]);
                    }

                    matches = matches
                        .DistinctBy(p => p.ProductId)
                        .OrderByDescending(p => p.IsPublished)
                        .ThenBy(p => p.ProductId)
                        .ToList();

                    if (matches.Count > 1)
                    {
                        existingDuplicateCount += matches.Count - 1;
                    }

                    var existing = matches.FirstOrDefault();

                    // ==================================
                    // PROGRESSIVE IMPORT
                    // Limit NEW products only.
                    // Existing products do not consume
                    // the new product import limit.
                    // ==================================

                    if (existing == null &&
                        createdCount >= maxProducts)
                    {
                        continue;
                    }

                    if (existing != null &&
                        updatedProductIds.Contains(existing.ProductId))
                    {
                        skippedCount++;
                        continue;
                    }

                    // ==================================
                    // SELECT AVAILABLE REPRESENTATIVE
                    // ==================================

                    var validVariants = variants
                        .Where(v => v.HasValidOffer)
                        .ToList();

                    FeedProduct? representative = null;

                    if (existing != null)
                    {
                        representative = validVariants
                            .FirstOrDefault(v =>
                                string.Equals(
                                    v.ExternalId,
                                    existing.ExternalProductId,
                                    StringComparison.OrdinalIgnoreCase));
                    }

                    representative ??= validVariants
                        .Where(v =>
                            !occupiedExternalIds.TryGetValue(
                                (
                                    v.AdvertiserId.ToUpperInvariant(),
                                    v.ExternalId.ToUpperInvariant()
                                ),
                                out var ownerId)
                            ||
                            (existing != null &&
                             ownerId == existing.ProductId))
                        .OrderBy(v => v.Price)
                        .ThenBy(
                            v => v.ExternalId,
                            StringComparer.OrdinalIgnoreCase)
                        .FirstOrDefault();

                    if (representative == null &&
                        existing == null)
                    {
                        skippedCount++;
                        continue;
                    }

                    Product? product = null;

                    if (existing != null)
                    {
                        product = await _context.Products.FindAsync(
                            new object[] { existing.ProductId },
                            cancellationToken);

                        if (product == null)
                        {
                            skippedCount++;
                            continue;
                        }
                    }

                    bool isNewProduct = product == null;

                    if (isNewProduct)
                    {
                        if (representative == null)
                        {
                            continue;
                        }

                        product = new Product
                        {
                            AffiliateProvider = "Awin",

                            AdvertiserId =
                                representative.AdvertiserId,

                            ExternalProductId =
                                representative.ExternalId,

                            ProductType = "AwinAffiliate",

                            IsPublished = false,

                            RequiresShipping = false,

                            CreatedAt = syncTime
                        };

                        _context.Products.Add(product);

                        createdCount++;
                    }
                    else
                    {
                        updatedCount++;

                        updatedProductIds.Add(product!.ProductId);
                    }

                    // ==================================
                    // STORE PERMANENT MODEL METADATA
                    // ==================================

                    product!.Audience = first.IsDreamPairs
                        ? FormatStoredAudience(modelAudience)
                        : product.Audience;

                    if (!string.IsNullOrWhiteSpace(first.ParentId))
                    {
                        product.ExternalParentProductId =
                            first.ParentId;
                    }

                    // ==================================
                    // UNAVAILABLE MODEL
                    // ==================================

                    if (representative == null)
                    {
                        product.Availability =
                            validVariants.Count > 0
                                ? "unknown"
                                : ResolveGroupAvailability(variants);

                        unavailableCount++;
                    }
                    else
                    {
                        bool variantChanged =
                            !string.Equals(
                                product.ExternalProductId,
                                representative.ExternalId,
                                StringComparison.OrdinalIgnoreCase);

                        // ==================================
                        // NEW PRODUCT CONTENT
                        // ==================================

                        if (isNewProduct)
                        {
                            product.Title =
                                LimitLength(
                                    representative.Title,
                                    200)
                                ?? string.Empty;

                            product.Description =
                                representative.Description;

                            product.ShortDescription =
                                LimitLength(
                                    representative.ShortDescription,
                                    500);

                            product.Category =
                                LimitLength(
                                    representative.Category,
                                    100)
                                ?? "Other";

                            product.Brand =
                                LimitLength(
                                    representative.Brand,
                                    200);

                            if (string.IsNullOrWhiteSpace(
                                product.Brand) &&
                                representative.IsDreamPairs)
                            {
                                product.Brand = "Dream Pairs";
                            }
                        }

                        // ==================================
                        // PRODUCT IMAGES
                        // ==================================

                        if (isNewProduct ||
                            (variantChanged &&
                             !string.IsNullOrWhiteSpace(
                                 representative.ImageUrl)))
                        {
                            product.ImageUrl =
                                representative.ImageUrl;

                            product.ImageUrl2 =
                                representative.AdditionalImages
                                    .ElementAtOrDefault(0);

                            product.ImageUrl3 =
                                representative.AdditionalImages
                                    .ElementAtOrDefault(1);

                            product.ImageUrl4 =
                                representative.AdditionalImages
                                    .ElementAtOrDefault(2);
                        }

                        // ==================================
                        // EXTERNAL ID SYNCHRONIZATION
                        // ==================================

                        if (variantChanged &&
                            !string.IsNullOrWhiteSpace(
                                product.ExternalProductId))
                        {
                            var oldIdentity = (
                                representative.AdvertiserId
                                    .ToUpperInvariant(),
                                product.ExternalProductId
                                    .ToUpperInvariant()
                            );

                            occupiedExternalIds.TryAdd(
                                oldIdentity,
                                product.ProductId);
                        }

                        product.ExternalProductId =
                            representative.ExternalId;

                        var newIdentity = (
                            representative.AdvertiserId
                                .ToUpperInvariant(),
                            representative.ExternalId
                                .ToUpperInvariant()
                        );

                        occupiedExternalIds[newIdentity] =
                            isNewProduct
                                ? -1
                                : product.ProductId;

                        // ==================================
                        // COMMERCIAL SYNCHRONIZATION
                        // ==================================

                        product.Price =
                            representative.Price;

                        product.SalePrice =
                            representative.SalePrice;

                        product.Currency =
                            representative.Currency;

                        product.AffiliateUrl =
                            representative.AffiliateUrl;

                        product.AffiliateProvider = "Awin";

                        product.ProductType = "AwinAffiliate";

                        product.AdvertiserName =
                            LimitLength(
                                FirstNonEmpty(
                                    representative.AdvertiserName,
                                    partnerName),
                                200);

                        product.Availability = "in_stock";

                        product.RequiresShipping = false;

                        product.StockQuantity = null;

                        product.WeightOz = null;

                        product.LengthIn = null;

                        product.WidthIn = null;

                        product.HeightIn = null;
                    }

                    product.LastSyncedAt = syncTime;

                    product.UpdatedAt = syncTime;

                    importedCount++;
                    pendingChanges++;

                    // ==================================
                    // BATCH DATABASE SAVE
                    // ==================================

                    if (pendingChanges >= BatchSize)
                    {
                        stage = "Batch Save";

                        await SaveAndNotifyIndexNowAsync(
                            cancellationToken);

                        _context.ChangeTracker.Clear();

                        pendingChanges = 0;

                        stage = "Product Processing";
                    }
                }

                // ==================================
                // FINAL DATABASE SAVE
                // ==================================

                stage = "Final Save";

                if (pendingChanges > 0)
                {
                    await SaveAndNotifyIndexNowAsync(
                        cancellationToken);
                }

                _context.ChangeTracker.Clear();

                _logger.LogInformation(
                    "[AWIN] Partner: {Partner}, " +
                    "Audience: {Audience}, " +
                    "Rows: {Rows}, Groups: {Groups}, " +
                    "Created: {Created}, Updated: {Updated}, " +
                    "Unavailable: {Unavailable}, " +
                    "Variants skipped: {Variants}, " +
                    "Existing duplicates: {ExistingDuplicates}, " +
                    "Audience skipped: {AudienceSkipped}, " +
                    "Skipped: {Skipped}, Total: {Total}",
                    partnerName,
                    audience,
                    rowsRead,
                    groups.Count,
                    createdCount,
                    updatedCount,
                    unavailableCount,
                    variantSkippedCount,
                    existingDuplicateCount,
                    audienceSkippedCount,
                    skippedCount,
                    importedCount);

                return importedCount;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                _context.ChangeTracker.Clear();

                throw;
            }
            catch (Exception ex)
            {
                _context.ChangeTracker.Clear();

                _logger.LogError(
                    "[AWIN] Partner {Partner} failed at " +
                    "{Stage}. Error: {ErrorType}",
                    partnerName,
                    stage,
                    ex.GetType().Name);

                throw new InvalidOperationException(
                    $"Awin import failed at stage: {stage}.");
            }
        }

        // ==========================================
        // GROUP AVAILABILITY
        // ==========================================

        private static string ResolveGroupAvailability(
            List<FeedProduct> variants)
        {
            if (variants.Any(v => v.HasValidOffer))
            {
                return "in_stock";
            }

            if (variants.Any(v =>
                v.Availability == "in_stock" ||
                v.Availability == "unknown"))
            {
                return "unknown";
            }

            if (variants.Any(v =>
                v.Availability == "preorder"))
            {
                return "preorder";
            }

            if (variants.Any(v =>
                v.Availability == "backorder"))
            {
                return "backorder";
            }

            return "out_of_stock";
        }

        // ==========================================
        // NORMALIZE AUDIENCE
        // ==========================================

        private static string NormalizeAudience(
            string? audience)
        {
            return audience?.Trim().ToLowerInvariant() switch
            {
                null or "" or "all" or "tous" => "all",

                "men" or "male" or "hommes" => "men",

                "women" or "female" or "femmes" => "women",

                "kids" or "children" or "enfants" => "kids",

                "unisex" or "mixte" => "unisex",

                "unknown" or "inconnu" => "unknown",

                _ => "invalid"
            };
        }

        private static string FormatStoredAudience(
            string audience)
        {
            return audience switch
            {
                "men" => "Men",

                "women" => "Women",

                "kids" => "Kids",

                "unisex" => "Unisex",

                _ => "Unknown"
            };
        }

        // ==========================================
        // DETECT PRODUCT AUDIENCE
        // ==========================================

        private static string DetectProductAudience(
            string? suitableFor,
            string? gender,
            string? title,
            string? thirdCategory,
            string? secondCategory,
            string? merchantUrl,
            string? description)
        {
            string primaryText = string.Join(
                " ",
                suitableFor,
                gender,
                title,
                thirdCategory,
                secondCategory);

            string audience =
                DetectAudienceFromText(primaryText);

            if (audience != "unknown")
            {
                return audience;
            }

            string urlText =
                merchantUrl?.Replace("-", " ")
                    .Replace("_", " ")
                ?? string.Empty;

            audience = DetectAudienceFromText(urlText);

            if (audience != "unknown")
            {
                return audience;
            }

            if (Regex.IsMatch(
                description ?? string.Empty,
                @"\b(kids|children|boys|girls|toddlers)\b",
                RegexOptions.IgnoreCase))
            {
                return "kids";
            }

            return "unknown";
        }

        private static string DetectAudienceFromText(
            string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "unknown";
            }

            string text = value
                .ToLowerInvariant()
                .Replace("’", "'");

            if (Regex.IsMatch(
                text,
                @"\b(kids?|children|child|boys?|girls?|toddlers?|infants?|youth)\b"))
            {
                return "kids";
            }

            if (Regex.IsMatch(text, @"\bunisex\b"))
            {
                return "unisex";
            }

            bool women = Regex.IsMatch(
                text,
                @"\b(women|womens|woman|female|ladies|lady)\b");

            bool men = Regex.IsMatch(
                text,
                @"\b(men|mens|man|male|gentlemen)\b");

            if (women && men)
            {
                return "unknown";
            }

            if (women)
            {
                return "women";
            }

            if (men)
            {
                return "men";
            }

            if (Regex.IsMatch(
                text,
                @"\b(stiletto|stilettos|kitten heels?|high heels?|heel sandals?|ballet flats?)\b"))
            {
                return "women";
            }

            return "unknown";
        }

        // ==========================================
        // MERCHANT MODEL KEY
        // ==========================================

        private static string? GetMerchantModelKey(
            string? merchantUrl)
        {
            if (!Uri.TryCreate(
                merchantUrl,
                UriKind.Absolute,
                out var uri))
            {
                return null;
            }

            if (uri.Scheme != Uri.UriSchemeHttps &&
                uri.Scheme != Uri.UriSchemeHttp)
            {
                return null;
            }

            string path = uri.AbsolutePath.TrimEnd('/');

            if (string.IsNullOrWhiteSpace(path) ||
                path == "/")
            {
                return null;
            }

            if (!Regex.IsMatch(
                path,
                @"/(products?|product-detail|productdetails|p|dp|detail)/[^/]+",
                RegexOptions.IgnoreCase))
            {
                return null;
            }

            return uri.Host.ToLowerInvariant() +
                   path.ToLowerInvariant();
        }

        // ==========================================
        // STREAM SIZE PROTECTION
        // ==========================================

        private static async Task CopyWithLimitAsync(
            Stream source,
            Stream destination,
            long maxBytes,
            CancellationToken cancellationToken)
        {
            var buffer = new byte[81920];

            long totalBytes = 0;

            int bytesRead;

            while ((bytesRead =
                await source.ReadAsync(
                    buffer.AsMemory(),
                    cancellationToken)) > 0)
            {
                totalBytes += bytesRead;

                if (totalBytes > maxBytes)
                {
                    throw new InvalidDataException(
                        "Feed exceeds the allowed size.");
                }

                await destination.WriteAsync(
                    buffer.AsMemory(0, bytesRead),
                    cancellationToken);
            }
        }

        // ==========================================
        // AVAILABILITY HELPERS
        // ==========================================

        private static string NormalizeAvailability(
            string? value)
        {
            var normalized = value?.Trim()
                .ToLowerInvariant()
                .Replace(" ", "_")
                .Replace("-", "_");

            return normalized switch
            {
                "in_stock" => "in_stock",

                "out_of_stock" => "out_of_stock",

                "preorder" => "preorder",

                "pre_order" => "preorder",

                "backorder" => "backorder",

                "back_order" => "backorder",

                _ => "unknown"
            };
        }

        private static string NormalizeClassicAvailability(
            string? inStock,
            string? stockStatus,
            string? preOrder,
            string? isForSale)
        {
            if (IsFalseValue(isForSale))
            {
                return "out_of_stock";
            }

            if (IsTrueValue(preOrder))
            {
                return "preorder";
            }

            var status = NormalizeAvailability(stockStatus);

            if (status == "preorder" ||
                status == "backorder")
            {
                return status;
            }

            if (IsFalseValue(inStock) ||
                status == "out_of_stock")
            {
                return "out_of_stock";
            }

            if (IsTrueValue(inStock) ||
                NormalizeAvailability(inStock) == "in_stock" ||
                status == "in_stock")
            {
                return "in_stock";
            }

            return "unknown";
        }

        private static bool IsTrueValue(string? value)
        {
            return value?.Trim().ToLowerInvariant()
                is "1" or "true" or "yes" or "y";
        }

        private static bool IsFalseValue(string? value)
        {
            return value?.Trim().ToLowerInvariant()
                is "0" or "false" or "no" or "n";
        }

        // ==========================================
        // PRICE HELPERS
        // ==========================================

        private static bool TryParsePrice(
            string? value,
            out decimal price,
            out string currency)
        {
            price = 0;

            currency = string.Empty;

            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var parts = value.Trim().Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries);

            if (parts.Length != 2)
            {
                return false;
            }

            currency = parts[1].ToUpperInvariant();

            return currency.Length == 3 &&
                TryParseDecimalPrice(
                    parts[0],
                    out price);
        }

        private static bool TryParseClassicPrice(
            string? value,
            string currency,
            out decimal price)
        {
            price = 0;

            if (string.IsNullOrWhiteSpace(value) ||
                currency.Length != 3)
            {
                return false;
            }

            if (TryParseDecimalPrice(
                value.Trim(),
                out price))
            {
                return true;
            }

            if (TryParsePrice(
                value,
                out decimal parsedPrice,
                out string parsedCurrency) &&
                parsedCurrency == currency)
            {
                price = parsedPrice;

                return true;
            }

            return false;
        }

        private static bool TryParseDecimalPrice(
            string value,
            out decimal price)
        {
            return decimal.TryParse(
                    value,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out price) &&
                price > 0 &&
                price <= 1000000 &&
                decimal.Round(price, 2) == price;
        }

        // ==========================================
        // IMAGE HELPERS
        // ==========================================

        private static List<string> ParseAdditionalImages(
            string? value,
            string? mainImage)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return new List<string>();
            }

            var candidates = value.Split(
                new[] { ',', '|' },
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries);

            return SelectAdditionalImages(
                mainImage,
                candidates);
        }

        private static List<string> SelectAdditionalImages(
            string? mainImage,
            params string?[] candidates)
        {
            var images = new List<string>();

            foreach (var candidate in candidates)
            {
                if (!IsValidUrl(candidate, 1000))
                {
                    continue;
                }

                if (string.Equals(
                    candidate,
                    mainImage,
                    StringComparison.Ordinal))
                {
                    continue;
                }

                if (images.Contains(candidate!))
                {
                    continue;
                }

                images.Add(candidate!);

                if (images.Count == 3)
                {
                    break;
                }
            }

            return images;
        }

        private static string? FirstValidImage(
            params string?[] values)
        {
            return values.FirstOrDefault(
                value => IsValidUrl(value, 1000));
        }

        // ==========================================
        // STRING HELPERS
        // ==========================================

        private static string? FirstNonEmpty(
            params string?[] values)
        {
            return values.FirstOrDefault(
                value => !string.IsNullOrWhiteSpace(value));
        }

        private static string? LimitLength(
            string? value,
            int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            value = value.Trim();

            return value.Length <= maxLength
                ? value
                : value.Substring(0, maxLength);
        }

        // ==========================================
        // AFFILIATE LINK VALIDATION
        // ==========================================

        private static bool IsValidAwinLink(
            string? value)
        {
            if (string.IsNullOrWhiteSpace(value) ||
                value.Length > 2000)
            {
                return false;
            }

            if (!Uri.TryCreate(
                value,
                UriKind.Absolute,
                out var uri))
            {
                return false;
            }

            if (uri.Scheme != Uri.UriSchemeHttps)
            {
                return false;
            }

            string host = uri.Host.ToLowerInvariant();

            return host == "awin1.com" ||
                host.EndsWith(
                    ".awin1.com",
                    StringComparison.Ordinal);
        }

        private static bool IsValidUrl(
            string? value,
            int maxLength)
        {
            return !string.IsNullOrWhiteSpace(value) &&
                value.Length <= maxLength &&
                Uri.TryCreate(
                    value,
                    UriKind.Absolute,
                    out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 uri.Scheme == Uri.UriSchemeHttp);
        }
    }
}