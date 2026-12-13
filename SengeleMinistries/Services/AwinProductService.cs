
using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System.Globalization;
using System.IO.Compression;

namespace SengeleMinistries.Services
{
    public class AwinProductService
    {
        private readonly ApplicationDbContext _context;
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AwinProductService> _logger;

        private static readonly SemaphoreSlim ImportLock =
            new SemaphoreSlim(1, 1);

        public AwinProductService(
            ApplicationDbContext context,
            HttpClient httpClient,
            IConfiguration configuration,
            ILogger<AwinProductService> logger)
        {
            _context = context;
            _httpClient = httpClient;
            _configuration = configuration;
            _logger = logger;
        }

        // ==========================================
        // FULL CATALOG IMPORT
        // ==========================================

        public Task<int> ImportFullCatalogAsync(
            CancellationToken cancellationToken = default)
        {
            return ImportProductsAsync(
                int.MaxValue,
                cancellationToken);
        }

        // ==========================================
        // DOWNLOAD AND IMPORT AWIN PRODUCT FEED
        // ==========================================

        public async Task<int> ImportProductsAsync(
            int maxProducts = 5,
            CancellationToken cancellationToken = default)
        {
            string stage = "Configuration";

            if (maxProducts <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxProducts));
            }

            await ImportLock.WaitAsync(cancellationToken);

            try
            {
                _logger.LogInformation(
                    "[AWIN] Starting product import. Limit: {Limit}",
                    maxProducts);

                var feedUrl =
                    _configuration["Awin:FeedUrl"];

                if (string.IsNullOrWhiteSpace(feedUrl))
                {
                    throw new InvalidOperationException(
                        "Awin feed URL is not configured.");
                }

                if (!Uri.TryCreate(
                    feedUrl.Trim(),
                    UriKind.Absolute,
                    out var feedUri) ||
                    feedUri.Scheme != Uri.UriSchemeHttps)
                {
                    throw new InvalidOperationException(
                        "Awin feed URL must be a valid HTTPS URL.");
                }

                // ======================================
                // DOWNLOAD PRODUCT FEED
                // ======================================

                stage = "HTTP Download";

                using var timeoutSource =
                    CancellationTokenSource
                        .CreateLinkedTokenSource(
                            cancellationToken);

                timeoutSource.CancelAfter(
                    TimeSpan.FromMinutes(2));

                var downloadToken = timeoutSource.Token;

                using var response =
                    await _httpClient.GetAsync(
                        feedUri,
                        HttpCompletionOption.ResponseHeadersRead,
                        downloadToken);

                _logger.LogInformation(
                    "[AWIN] HTTP status code: {StatusCode}",
                    (int)response.StatusCode);

                response.EnsureSuccessStatusCode();

                // ======================================
                // READ DOWNLOADED FILE
                // ======================================

                stage = "Read Downloaded File";

                const long maxDownloadBytes =
                    50L * 1024 * 1024;

                if (response.Content.Headers.ContentLength
                    > maxDownloadBytes)
                {
                    throw new InvalidDataException(
                        "Awin feed exceeds the download limit.");
                }

                await using var responseStream =
                    await response.Content.ReadAsStreamAsync(
                        downloadToken);

                using var memoryStream =
                    new MemoryStream();

                var buffer = new byte[81920];

                int bytesRead;

                while ((bytesRead =
                    await responseStream.ReadAsync(
                        buffer.AsMemory(),
                        downloadToken)) > 0)
                {
                    if (memoryStream.Length + bytesRead >
                        maxDownloadBytes)
                    {
                        throw new InvalidDataException(
                            "Awin feed exceeds the download limit.");
                    }

                    await memoryStream.WriteAsync(
                        buffer.AsMemory(0, bytesRead),
                        downloadToken);
                }

                if (memoryStream.Length == 0)
                {
                    throw new InvalidDataException(
                        "Awin returned an empty file.");
                }

                _logger.LogInformation(
                    "[AWIN] Downloaded file size: {FileSize} bytes",
                    memoryStream.Length);

                memoryStream.Position = 0;

                // ======================================
                // DETECT GZIP OR STANDARD CSV
                // ======================================

                stage = "File Format Detection";

                int firstByte = memoryStream.ReadByte();
                int secondByte = memoryStream.ReadByte();

                memoryStream.Position = 0;

                bool isGzip =
                    firstByte == 0x1F &&
                    secondByte == 0x8B;

                _logger.LogInformation(
                    "[AWIN] Detected file format: {FileFormat}",
                    isGzip ? "GZIP" : "Uncompressed");

                using Stream csvStream = isGzip
                    ? new GZipStream(
                        memoryStream,
                        CompressionMode.Decompress,
                        leaveOpen: true)
                    : memoryStream;

                using var reader =
                    new StreamReader(csvStream);

                // ======================================
                // CSV CONFIGURATION
                // ======================================

                stage = "CSV Header Validation";

                var csvConfig = new CsvConfiguration(
                    CultureInfo.InvariantCulture)
                {
                    HasHeaderRecord = true,
                    Delimiter = ",",
                    TrimOptions = TrimOptions.Trim,

                    ExceptionMessagesContainRawData = false,

                    PrepareHeaderForMatch = args =>
                        args.Header.Trim().ToLowerInvariant()
                };

                using var csv =
                    new CsvReader(reader, csvConfig);

                if (!await csv.ReadAsync())
                {
                    throw new InvalidDataException(
                        "Awin CSV file is empty.");
                }

                csv.ReadHeader();

                var headers =
                    csv.HeaderRecord ?? Array.Empty<string>();

                var availableHeaders =
                    new HashSet<string>(
                        headers.Select(h => h.Trim()),
                        StringComparer.OrdinalIgnoreCase);

                string[] requiredHeaders =
                {
                    "id",
                    "advertiser_id",
                    "title",
                    "aw_deep_link",
                    "availability",
                    "price"
                };

                var missingHeaders =
                    requiredHeaders
                        .Where(h =>
                            !availableHeaders.Contains(h))
                        .ToList();

                if (missingHeaders.Any())
                {
                    _logger.LogWarning(
                        "[AWIN] Missing required CSV columns: {Columns}",
                        string.Join(", ", missingHeaders));

                    throw new InvalidDataException(
                        "Awin CSV format does not match the expected feed.");
                }

                string? ReadOptionalField(string name)
                {
                    return availableHeaders.Contains(name)
                        ? csv.GetField(name)
                        : null;
                }

                // ======================================
                // IMPORT COUNTERS
                // ======================================

                int importedCount = 0;
                int rowsRead = 0;
                int skippedCount = 0;
                int createdCount = 0;
                int updatedCount = 0;
                int unavailableCount = 0;
                int duplicateCount = 0;

                var syncTime = DateTime.UtcNow;

                var processedProducts =
                    new HashSet<(string AdvertiserId,
                                 string ExternalProductId)>();

                // ======================================
                // LOAD EXISTING AWIN PRODUCTS
                // ======================================

                stage = "Load Existing Products";

                var existingProducts =
                    await _context.Products
                        .Where(p =>
                            p.AffiliateProvider == "Awin" &&
                            p.AdvertiserId != null &&
                            p.ExternalProductId != null)
                        .ToListAsync(cancellationToken);

                var productLookup =
                    existingProducts.ToDictionary(
                        p => (
                            p.AdvertiserId!.ToUpperInvariant(),
                            p.ExternalProductId!.ToUpperInvariant()
                        ),
                        p => p);

                _logger.LogInformation(
                    "[AWIN] Existing products loaded: {Count}",
                    existingProducts.Count);

                // ======================================
                // PROCESS PRODUCT FEED
                // ======================================

                stage = "CSV Product Processing";

                while (importedCount < maxProducts &&
                       await csv.ReadAsync())
                {
                    cancellationToken
                        .ThrowIfCancellationRequested();

                    rowsRead++;

                    var externalProductId =
                        csv.GetField("id")?.Trim();

                    var advertiserId =
                        csv.GetField("advertiser_id")?.Trim();

                    var advertiserName =
                        ReadOptionalField("advertiser_name");

                    var title =
                        csv.GetField("title")?.Trim();

                    var description =
                        ReadOptionalField("description");

                    var affiliateUrl =
                        csv.GetField("aw_deep_link")?.Trim();

                    var imageUrl =
                        ReadOptionalField("image_link")?.Trim();

                    var category =
                        ReadOptionalField(
                            "google_product_category");

                    if (string.IsNullOrWhiteSpace(category))
                    {
                        category =
                            ReadOptionalField("product_type");
                    }

                    var brand =
                        ReadOptionalField("brand");

                    var availability =
                        NormalizeAvailability(
                            csv.GetField("availability"));

                    var priceText =
                        csv.GetField("price");

                    var salePriceText =
                        ReadOptionalField("sale_price");

                    // ==================================
                    // VALIDATE PRODUCT IDENTIFIERS
                    // ==================================

                    if (string.IsNullOrWhiteSpace(
                            externalProductId) ||
                        string.IsNullOrWhiteSpace(
                            advertiserId) ||
                        externalProductId.Length > 200 ||
                        advertiserId.Length > 100)
                    {
                        skippedCount++;
                        continue;
                    }

                    var productKey = (
                        advertiserId.ToUpperInvariant(),
                        externalProductId.ToUpperInvariant()
                    );

                    if (processedProducts.Contains(productKey))
                    {
                        duplicateCount++;
                        continue;
                    }

                    productLookup.TryGetValue(
                        productKey,
                        out var product);

                    bool isNewProduct = product == null;

                    bool isAvailable =
                        availability == "in_stock";

                    // ==================================
                    // UPDATE UNAVAILABLE PRODUCTS
                    // ==================================

                    if (!isAvailable)
                    {
                        // Do not create new unavailable products.
                        if (product == null)
                        {
                            skippedCount++;
                            continue;
                        }

                        // Preserve existing publication status.
                        // The public shop disables purchasing
                        // when availability is not in_stock.

                        product.Availability = availability;

                        product.LastSyncedAt = syncTime;
                        product.UpdatedAt = syncTime;

                        if (IsValidAwinLink(affiliateUrl))
                        {
                            product.AffiliateUrl = affiliateUrl;
                        }

                        processedProducts.Add(productKey);

                        unavailableCount++;
                        updatedCount++;
                        importedCount++;

                        continue;
                    }

                    // ==================================
                    // VALIDATE AVAILABLE PRODUCTS
                    // ==================================

                    if (string.IsNullOrWhiteSpace(title) ||
                        !IsValidAwinLink(affiliateUrl))
                    {
                        skippedCount++;
                        continue;
                    }

                    if (!TryParsePrice(
                        priceText,
                        out decimal price,
                        out string currency))
                    {
                        skippedCount++;
                        continue;
                    }

                    // USD products only.
                    if (currency != "USD")
                    {
                        skippedCount++;
                        continue;
                    }

                    decimal? salePrice = null;

                    if (TryParsePrice(
                        salePriceText,
                        out decimal parsedSalePrice,
                        out string saleCurrency) &&
                        saleCurrency == currency &&
                        parsedSalePrice < price)
                    {
                        salePrice = parsedSalePrice;
                    }

                    // ==================================
                    // CREATE NEW PRODUCT
                    // ==================================

                    if (product == null)
                    {
                        product = new Product
                        {
                            AffiliateProvider = "Awin",

                            AdvertiserId = advertiserId,

                            ExternalProductId =
                                externalProductId,

                            ProductType = "AwinAffiliate",

                            IsPublished = false,

                            CreatedAt = syncTime
                        };

                        _context.Products.Add(product);

                        productLookup.Add(
                            productKey,
                            product);

                        createdCount++;
                    }
                    else
                    {
                        updatedCount++;
                    }

                    // ==================================
                    // PRODUCT EDITORIAL INFORMATION
                    // ==================================

                    if (isNewProduct)
                    {
                        product.Title =
                            LimitLength(title, 200)
                            ?? string.Empty;

                        product.Description = description;

                        product.ShortDescription =
                            LimitLength(description, 500);

                        product.Category =
                            LimitLength(category, 100)
                            ?? "Other";

                        product.Brand =
                            LimitLength(brand, 200);

                        product.ImageUrl =
                            IsValidUrl(imageUrl, 1000)
                                ? imageUrl
                                : null;

                        // Additional product images.
                        var additionalImages =
                            ParseAdditionalImages(
                                ReadOptionalField(
                                    "additional_image_link"),
                                product.ImageUrl);

                        product.ImageUrl2 =
                            additionalImages.ElementAtOrDefault(0);

                        product.ImageUrl3 =
                            additionalImages.ElementAtOrDefault(1);

                        product.ImageUrl4 =
                            additionalImages.ElementAtOrDefault(2);
                    }

                    // Existing titles, descriptions,
                    // categories, brands and images
                    // remain unchanged.
                    //
                    // This protects manual admin edits.

                    // ==================================
                    // SYNCHRONIZE COMMERCIAL INFORMATION
                    // ==================================

                    product.Price = price;

                    product.SalePrice = salePrice;

                    product.Currency = currency;

                    product.AffiliateUrl = affiliateUrl;

                    product.AffiliateProvider = "Awin";

                    product.ProductType = "AwinAffiliate";

                    product.AdvertiserName =
                        LimitLength(advertiserName, 200);

                    product.Availability = availability;

                    // ==================================
                    // PARTNER SHIPPING
                    // ==================================

                    product.RequiresShipping = false;

                    product.StockQuantity = null;

                    product.WeightOz = null;
                    product.LengthIn = null;
                    product.WidthIn = null;
                    product.HeightIn = null;

                    // ==================================
                    // SYNCHRONIZATION TIMESTAMPS
                    // ==================================

                    product.LastSyncedAt = syncTime;

                    product.UpdatedAt = syncTime;

                    processedProducts.Add(productKey);

                    importedCount++;

                    if (importedCount % 100 == 0)
                    {
                        _logger.LogInformation(
                            "[AWIN] {Count} products prepared.",
                            importedCount);
                    }
                }

                // ======================================
                // SAVE PRODUCTS
                // ======================================

                stage = "Database Save";

                _logger.LogInformation(
                    "[AWIN] Saving {ProductCount} products.",
                    importedCount);

                await _context.SaveChangesAsync(
                    cancellationToken);

                // ======================================
                // IMPORT SUMMARY
                // ======================================

                _logger.LogInformation(
                    "[AWIN] Import completed successfully.");

                _logger.LogInformation(
                    "[AWIN] Rows read: {RowsRead}",
                    rowsRead);

                _logger.LogInformation(
                    "[AWIN] New products: {CreatedCount}",
                    createdCount);

                _logger.LogInformation(
                    "[AWIN] Updated products: {UpdatedCount}",
                    updatedCount);

                _logger.LogInformation(
                    "[AWIN] Unavailable products updated: {Count}",
                    unavailableCount);

                _logger.LogInformation(
                    "[AWIN] Duplicate rows skipped: {Count}",
                    duplicateCount);

                _logger.LogInformation(
                    "[AWIN] Other skipped products: {Count}",
                    skippedCount);

                _logger.LogInformation(
                    "[AWIN] Total imported or updated: {Count}",
                    importedCount);

                return importedCount;
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning(
                    "[AWIN] Import cancelled at stage: {Stage}",
                    stage);

                throw;
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(
                    "[AWIN] HTTP request failed. Stage: {Stage}. Status: {StatusCode}",
                    stage,
                    ex.StatusCode.HasValue
                        ? ((int)ex.StatusCode.Value).ToString()
                        : "Unavailable");

                throw new InvalidOperationException(
                    "Awin HTTP download failed.");
            }
            catch (OperationCanceledException)
            {
                _logger.LogError(
                    "[AWIN] Request timed out at stage: {Stage}",
                    stage);

                throw new InvalidOperationException(
                    "Awin request timed out.");
            }
            catch (DbUpdateException ex)
            {
                _logger.LogError(
                    "[AWIN] Database update failed. Stage: {Stage}. Error type: {ErrorType}",
                    stage,
                    ex.InnerException?.GetType().Name
                        ?? ex.GetType().Name);

                throw new InvalidOperationException(
                    "Awin database update failed.");
            }
            catch (Exception ex)
            {
                // Never expose the private feed URL.

                _logger.LogError(
                    "[AWIN] Import failed. Stage: {Stage}. Error type: {ErrorType}",
                    stage,
                    ex.GetType().Name);

                throw new InvalidOperationException(
                    $"Awin import failed at stage: {stage}.");
            }
            finally
            {
                ImportLock.Release();
            }
        }

        // ==========================================
        // AVAILABILITY NORMALIZATION
        // ==========================================

        private static string NormalizeAvailability(
            string? value)
        {
            var normalized =
                value?.Trim()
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

        // ==========================================
        // PRICE CONVERSION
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

            currency =
                parts[1].ToUpperInvariant();

            return currency.Length == 3 &&
                decimal.TryParse(
                    parts[0],
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out price) &&
                price > 0 &&
                price <= 1000000 &&
                decimal.Round(price, 2) == price;
        }

        // ==========================================
        // ADDITIONAL PRODUCT IMAGES
        // ==========================================

        private static List<string> ParseAdditionalImages(
            string? value,
            string? mainImage)
        {
            var images = new List<string>();

            if (string.IsNullOrWhiteSpace(value))
            {
                return images;
            }

            var candidates = value.Split(
                new[] { ',', '|' },
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries);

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

                if (images.Contains(candidate))
                {
                    continue;
                }

                images.Add(candidate);

                if (images.Count == 3)
                {
                    break;
                }
            }

            return images;
        }

        // ==========================================
        // STRING LENGTH VALIDATION
        // ==========================================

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
        // AWIN AFFILIATE URL VALIDATION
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

            string host =
                uri.Host.ToLowerInvariant();

            return host == "awin1.com" ||
                   host.EndsWith(
                       ".awin1.com",
                       StringComparison.Ordinal);
        }

        // ==========================================
        // IMAGE URL VALIDATION
        // ==========================================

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
