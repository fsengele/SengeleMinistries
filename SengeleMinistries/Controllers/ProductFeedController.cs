using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SengeleMinistries.Controllers
{
    public class ProductFeedController : Controller
    {
        private readonly ApplicationDbContext _context;

        private const string WebsiteUrl =
            "https://www.sengeleministries.com";

        public ProductFeedController(
            ApplicationDbContext context)
        {
            _context = context;
        }

        // ==========================================
        // PINTEREST PRODUCT FEED
        // ==========================================

        [AllowAnonymous]
        [HttpGet("/feeds/pinterest.csv")]
        [ResponseCache(
            NoStore = true,
            Location = ResponseCacheLocation.None)]
        public async Task<IActionResult> Pinterest(
            CancellationToken cancellationToken)
        {
            var products = await _context.Products
                .AsNoTracking()
                .Where(p =>
                    p.IsPublished &&
                    p.ProductType == "OwnProduct" &&
                    p.Price > 0 &&
                    p.Currency == "USD" &&
                    p.StockQuantity.HasValue &&
                    p.StockQuantity.Value >= 0 &&
                    p.ImageUrl != null)
                .OrderBy(p => p.ProductId)
                .ToListAsync(cancellationToken);

            var csv = new StringBuilder();

            // Pinterest CSV columns
            csv.AppendLine(
                "id,title,description,link,image_link," +
                "price,availability,condition,brand," +
                "product_type,sale_price," +
                "google_product_category");

            foreach (var product in products)
            {
                string title = CleanText(product.Title);

                string description = CleanText(
                    string.IsNullOrWhiteSpace(
                        product.Description)
                        ? product.ShortDescription
                        : product.Description);

                string imageUrl =
                    GetImageUrl(product.ImageUrl);

                if (string.IsNullOrWhiteSpace(title) ||
                    string.IsNullOrWhiteSpace(description) ||
                    string.IsNullOrWhiteSpace(imageUrl))
                {
                    continue;
                }

                string productUrl =
                    $"{WebsiteUrl}/Shop/Details/{product.ProductId}";

                string availability =
                    product.StockQuantity.GetValueOrDefault() > 0
                        ? "in stock"
                        : "out of stock";

                string price =
                    product.Price.ToString(
                        "0.00",
                        CultureInfo.InvariantCulture) + " USD";

                string salePrice = "";

                if (product.SalePrice.HasValue &&
                    product.SalePrice.Value > 0 &&
                    product.SalePrice.Value < product.Price)
                {
                    salePrice =
                        product.SalePrice.Value.ToString(
                            "0.00",
                            CultureInfo.InvariantCulture) + " USD";
                }

                string googleCategory =
                    GetGoogleProductCategory(
                        product.Category,
                        title);

                string condition =
                    GetProductCondition(product.Condition);

                string[] fields =
                {
                    product.ProductId.ToString(
                        CultureInfo.InvariantCulture),

                    title,
                    description,
                    productUrl,
                    imageUrl,
                    price,
                    availability,
                    condition,
                    CleanText(product.Brand),
                    CleanText(product.Category),
                    salePrice,
                    googleCategory
                };

                csv.AppendLine(
                    string.Join(
                        ",",
                        fields.Select(EscapeCsv)));
            }

            return Content(
                csv.ToString(),
                "text/csv; charset=utf-8",
                Encoding.UTF8);
        }

        // ==========================================
        // GOOGLE PRODUCT CATEGORY
        // ==========================================

        private static string GetGoogleProductCategory(
            string? category,
            string? title)
        {
            string normalizedTitle =
                CleanText(title).ToLowerInvariant();

            string normalizedCategory =
                CleanText(category).ToLowerInvariant();

            // Audio production equipment
            if (normalizedTitle.Contains("rodecaster") ||
                normalizedTitle.Contains("audio mixer") ||
                normalizedTitle.Contains("mixing console"))
            {
                return "Electronics > Audio > Audio Components";
            }

            // Bibles and books
            if (Regex.IsMatch(
                normalizedTitle,
                @"\bbibles?\b"))
            {
                return "Media > Books";
            }

            // Match store categories
            return normalizedCategory switch
            {
                "books" =>
                    "Media > Books",

                "apparel" =>
                    "Apparel & Accessories",

                "electronics" =>
                    "Electronics",

                "computers & accessories" =>
                    "Electronics",

                "home & garden" =>
                    "Home & Garden",

                "furniture" =>
                    "Furniture",

                "bathroom & kitchen" =>
                    "Home & Garden",

                "hardware" =>
                    "Hardware",

                "hardware & tools" =>
                    "Hardware",

                "health & beauty" =>
                    "Health & Beauty",

                "sports & outdoors" =>
                    "Sporting Goods",

                "shoes & accessories" =>
                    "Apparel & Accessories",

                "office & school supplies" =>
                    "Office Supplies",

                "automotive" =>
                    "Vehicles & Parts",

                "home appliances" =>
                    "Home & Garden",

                "kitchen appliances" =>
                    "Home & Garden",

                "lighting" =>
                    "Home & Garden",

                "jewelry & watches" =>
                    "Apparel & Accessories",

                "toys & games" =>
                    "Toys & Games",

                "baby products" =>
                    "Baby & Toddler",

                "pet supplies" =>
                    "Animals & Pet Supplies",

                _ => string.Empty
            };
        }

        // ==========================================
        // PRODUCT CONDITION
        // ==========================================

        private static string GetProductCondition(
            string? condition)
        {
            return condition?.Trim().ToLowerInvariant() switch
            {
                "new" => "new",

                "likenew" => "used",

                "verygood" => "used",

                "good" => "used",

                "fair" => "used",

                "refurbished" => "refurbished",

                _ => string.Empty
            };
        }

        // ==========================================
        // CLEAN PRODUCT TEXT
        // ==========================================

        private static string CleanText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            string text =
                System.Net.WebUtility.HtmlDecode(value);

            text = Regex.Replace(
                text,
                "<[^>]*>",
                " ");

            text = Regex.Replace(
                text,
                @"\s+",
                " ");

            return text.Trim();
        }

        // ==========================================
        // GENERATE PUBLIC IMAGE URL
        // ==========================================

        private static string GetImageUrl(
            string? imageUrl)
        {
            if (string.IsNullOrWhiteSpace(imageUrl))
            {
                return string.Empty;
            }

            imageUrl = imageUrl.Trim();

            if (imageUrl.StartsWith("//"))
            {
                return string.Empty;
            }

            if (imageUrl.StartsWith("~/"))
            {
                imageUrl = imageUrl.Substring(1);
            }

            if (imageUrl.StartsWith("/"))
            {
                imageUrl = WebsiteUrl + imageUrl;
            }

            if (Uri.TryCreate(
                    imageUrl,
                    UriKind.Absolute,
                    out var uri) &&
                uri.Scheme == Uri.UriSchemeHttps &&
                string.IsNullOrEmpty(uri.UserInfo))
            {
                return uri.AbsoluteUri;
            }

            return string.Empty;
        }

        // ==========================================
        // ESCAPE CSV VALUES
        // ==========================================

        private static string EscapeCsv(string? value)
        {
            value ??= string.Empty;

            return "\"" +
                value.Replace("\"", "\"\"") +
                "\"";
        }
    }
}