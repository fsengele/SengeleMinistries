
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using System.Globalization;

namespace SengeleMinistries.Areas.Admin.Controllers
{
    [Area("Admin")]
    [Authorize(Policy = "AdminOnly")]
    public class ProductsController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly AwinProductService _awinProductService;

        public ProductsController(
            ApplicationDbContext context,
            AwinProductService awinProductService)
        {
            _context = context;
            _awinProductService = awinProductService;
        }

        // ==========================================
        // INDEX
        // ==========================================

        public async Task<IActionResult> Index()
        {
            var products = await _context.Products
                .AsNoTracking()
                .OrderByDescending(p => p.CreatedAt)
                .ToListAsync();

            return View(products);
        }

        // ==========================================
        // LOAD DYNAMIC CATEGORIES
        // ==========================================

        private async Task LoadCategoriesAsync()
        {
            var categories = await _context.Products
                .AsNoTracking()
                .Where(p => p.Category != null &&
                            p.Category != "")
                .Select(p => p.Category)
                .Distinct()
                .OrderBy(c => c)
                .ToListAsync();

            ViewData["Categories"] = categories;
        }

        // ==========================================
        // IMPORT FIVE AWIN TEST PRODUCTS
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImportAwin(
            CancellationToken cancellationToken)
        {
            try
            {
                int importedCount =
                    await _awinProductService.ImportProductsAsync(
                        5,
                        cancellationToken);

                TempData["SuccessMessage"] =
                    $"{importedCount} Awin product(s) imported or updated successfully in test mode.";
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] =
                    "Awin test import failed. Please check the feed configuration and try again.";
            }

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // IMPORT FULL AWIN CATALOG
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImportFullAwin(
            CancellationToken cancellationToken)
        {
            try
            {
                int importedCount =
                    await _awinProductService
                        .ImportFullCatalogAsync(
                            cancellationToken);

                if (importedCount > 0)
                {
                    TempData["SuccessMessage"] =
                        $"Full Awin catalog import completed successfully. " +
                        $"{importedCount} product(s) imported or updated. " +
                        "New products have been saved as drafts. " +
                        "Existing publication settings have been preserved.";
                }
                else
                {
                    TempData["SuccessMessage"] =
                        "Awin catalog import completed. " +
                        "No eligible products were imported or updated.";
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] =
                    "Full Awin catalog import failed. " +
                    "Please check the application logs and feed configuration.";
            }

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // AMAZON LINK VALIDATION
        // ==========================================

        private static bool IsValidAmazonLink(string? link)
        {
            if (string.IsNullOrWhiteSpace(link))
                return false;

            if (link.Length > 2000)
                return false;

            if (!Uri.TryCreate(
                link.Trim(),
                UriKind.Absolute,
                out var uri))
                return false;

            if (uri.Scheme != Uri.UriSchemeHttps)
                return false;

            string host = uri.Host.ToLowerInvariant();

            if (host == "link.amazon" ||
                host == "amzn.to")
                return true;

            string[] amazonDomains =
            {
                "amazon.com",
                "amazon.ca",
                "amazon.co.uk"
            };

            return amazonDomains.Any(domain =>
                host == domain ||
                host.EndsWith(
                    "." + domain,
                    StringComparison.Ordinal));
        }

        // ==========================================
        // AWIN LINK VALIDATION
        // ==========================================

        private static bool IsValidAwinLink(string? link)
        {
            if (string.IsNullOrWhiteSpace(link))
                return false;

            if (link.Length > 2000)
                return false;

            if (!Uri.TryCreate(
                link.Trim(),
                UriKind.Absolute,
                out var uri))
                return false;

            if (uri.Scheme != Uri.UriSchemeHttps)
                return false;

            string host = uri.Host.ToLowerInvariant();

            return host == "awin1.com" ||
                   host.EndsWith(
                       ".awin1.com",
                       StringComparison.Ordinal);
        }

        // ==========================================
        // DECIMAL PRICE PARSING
        // ==========================================

        private static bool TryParsePrice(
            string? value,
            out decimal result)
        {
            result = 0;

            if (string.IsNullOrWhiteSpace(value))
                return false;

            string normalized = value.Trim();

            // Accept French and English decimal separators.
            // Do not accept thousands separators.

            if (normalized.Contains(',') &&
                normalized.Contains('.'))
            {
                return false;
            }

            normalized = normalized.Replace(',', '.');

            return decimal.TryParse(
                normalized,
                NumberStyles.AllowDecimalPoint |
                NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out result);
        }

        // ==========================================
        // NORMALIZE FORM PRICES
        // ==========================================

        private void NormalizePrices(Product product)
        {
            if (product.ProductType == "AmazonAffiliate")
                return;

            if (Request.Form.TryGetValue(
                nameof(Product.Price),
                out var priceValue))
            {
                ModelState.Remove(nameof(Product.Price));

                if (TryParsePrice(
                    priceValue.ToString(),
                    out decimal price))
                {
                    product.Price = price;
                }
                else
                {
                    ModelState.AddModelError(
                        nameof(Product.Price),
                        "Please enter a valid price, such as 569, 569.99 or 569,99.");
                }
            }

            if (Request.Form.TryGetValue(
                nameof(Product.SalePrice),
                out var salePriceValue))
            {
                ModelState.Remove(nameof(Product.SalePrice));

                string rawSalePrice =
                    salePriceValue.ToString();

                if (string.IsNullOrWhiteSpace(rawSalePrice))
                {
                    product.SalePrice = null;
                }
                else if (TryParsePrice(
                    rawSalePrice,
                    out decimal salePrice))
                {
                    product.SalePrice = salePrice;
                }
                else
                {
                    ModelState.AddModelError(
                        nameof(Product.SalePrice),
                        "Please enter a valid sale price.");
                }
            }
        }

        // ==========================================
        // CLEAR AFFILIATE METADATA
        // ==========================================

        private static void ClearFeedMetadata(Product product)
        {
            product.ExternalProductId = null;
            product.AdvertiserId = null;
            product.AdvertiserName = null;
            product.LastSyncedAt = null;
            product.Availability = null;
        }

        // ==========================================
        // DISABLE LOCAL SHIPPING
        // ==========================================

        private void DisableLocalShipping(Product product)
        {
            product.StockQuantity = null;
            product.RequiresShipping = false;

            product.WeightOz = null;
            product.LengthIn = null;
            product.WidthIn = null;
            product.HeightIn = null;

            ModelState.Remove(nameof(Product.StockQuantity));
            ModelState.Remove(nameof(Product.RequiresShipping));
            ModelState.Remove(nameof(Product.WeightOz));
            ModelState.Remove(nameof(Product.LengthIn));
            ModelState.Remove(nameof(Product.WidthIn));
            ModelState.Remove(nameof(Product.HeightIn));
        }

        // ==========================================
        // PRODUCT VALIDATION
        // ==========================================

        private void ValidateProduct(Product product)
        {
            if (string.IsNullOrWhiteSpace(product.Title))
            {
                ModelState.AddModelError(
                    nameof(Product.Title),
                    "Title is required.");
            }

            if (string.IsNullOrWhiteSpace(product.Category))
            {
                ModelState.AddModelError(
                    nameof(Product.Category),
                    "Category is required.");
            }

            if (product.ProductType != "OwnProduct" &&
                product.ProductType != "AmazonAffiliate" &&
                product.ProductType != "AwinAffiliate")
            {
                ModelState.AddModelError(
                    nameof(Product.ProductType),
                    "Please select a valid product type.");
            }

            // ======================================
            // OWN PRODUCTS
            // ======================================

            if (product.ProductType == "OwnProduct")
            {
                if (product.Price < 0 ||
                    product.Price > 1000000 ||
                    decimal.Round(product.Price, 2) != product.Price)
                {
                    ModelState.AddModelError(
                        nameof(Product.Price),
                        "Please enter a valid price between 0 and 1000000 with no more than two decimal places.");
                }

                if (product.SalePrice.HasValue &&
                    (product.SalePrice.Value <= 0 ||
                     product.SalePrice.Value >= product.Price ||
                     decimal.Round(product.SalePrice.Value, 2) !=
                     product.SalePrice.Value))
                {
                    ModelState.AddModelError(
                        nameof(Product.SalePrice),
                        "Sale price must be positive and lower than the regular price.");
                }

                product.AffiliateUrl = null;
                product.AffiliateProvider = null;

                ClearFeedMetadata(product);

                ModelState.Remove(
                    nameof(Product.AffiliateUrl));

                if (!product.RequiresShipping)
                {
                    product.WeightOz = null;
                    product.LengthIn = null;
                    product.WidthIn = null;
                    product.HeightIn = null;

                    ModelState.Remove(nameof(Product.WeightOz));
                    ModelState.Remove(nameof(Product.LengthIn));
                    ModelState.Remove(nameof(Product.WidthIn));
                    ModelState.Remove(nameof(Product.HeightIn));
                }
            }

            // ======================================
            // AMAZON AFFILIATE PRODUCTS
            // ======================================

            if (product.ProductType == "AmazonAffiliate")
            {
                if (string.IsNullOrWhiteSpace(
                    product.AffiliateUrl))
                {
                    ModelState.AddModelError(
                        nameof(Product.AffiliateUrl),
                        "Amazon affiliate link is required.");
                }
                else if (!IsValidAmazonLink(
                    product.AffiliateUrl))
                {
                    ModelState.AddModelError(
                        nameof(Product.AffiliateUrl),
                        "Please enter a valid Amazon HTTPS link.");
                }

                product.AffiliateProvider = "Amazon";

                ClearFeedMetadata(product);

                // Preserve existing Amazon pricing behavior.

                product.Price = 0;
                product.SalePrice = null;

                ModelState.Remove(nameof(Product.Price));
                ModelState.Remove(nameof(Product.SalePrice));

                DisableLocalShipping(product);
            }

            // ======================================
            // AWIN AFFILIATE PRODUCTS
            // ======================================

            if (product.ProductType == "AwinAffiliate")
            {
                if (string.IsNullOrWhiteSpace(
                    product.AffiliateUrl))
                {
                    ModelState.AddModelError(
                        nameof(Product.AffiliateUrl),
                        "Awin affiliate link is required.");
                }
                else if (!IsValidAwinLink(
                    product.AffiliateUrl))
                {
                    ModelState.AddModelError(
                        nameof(Product.AffiliateUrl),
                        "Please enter a valid Awin HTTPS tracking link.");
                }

                product.AffiliateProvider = "Awin";

                // Allow manual price updates.

                if (product.Price <= 0 ||
                    product.Price > 1000000 ||
                    decimal.Round(product.Price, 2) != product.Price)
                {
                    ModelState.AddModelError(
                        nameof(Product.Price),
                        "A valid Awin product price is required.");
                }

                if (product.SalePrice.HasValue &&
                    (product.SalePrice.Value <= 0 ||
                     product.SalePrice.Value >= product.Price ||
                     decimal.Round(product.SalePrice.Value, 2) !=
                     product.SalePrice.Value))
                {
                    ModelState.AddModelError(
                        nameof(Product.SalePrice),
                        "Sale price must be positive and lower than the regular price.");
                }

                // USD currency support.

                if (!string.Equals(
                    product.Currency,
                    "USD",
                    StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError(
                        nameof(Product.Currency),
                        "Only USD prices are supported at this time.");
                }

                product.Currency = "USD";

                // Allow manual availability updates.

                product.Availability =
                    product.Availability?
                        .Trim()
                        .ToLowerInvariant();

                if (product.Availability != "in_stock" &&
                    product.Availability != "out_of_stock" &&
                    product.Availability != "preorder" &&
                    product.Availability != "backorder" &&
                    product.Availability != "unknown")
                {
                    ModelState.AddModelError(
                        nameof(Product.Availability),
                        "Please select a valid availability status.");
                }

                // Published products may remain visible
                // when unavailable. The public Shop
                // disables their purchase button.

                DisableLocalShipping(product);
            }
        }

        // ==========================================
        // CREATE - GET
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Create()
        {
            await LoadCategoriesAsync();

            return View(new Product());
        }

        // ==========================================
        // CREATE - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(Product product)
        {
            ModelState.Remove(nameof(Product.ProductId));
            ModelState.Remove(nameof(Product.CreatedAt));
            ModelState.Remove(nameof(Product.UpdatedAt));

            ModelState.Remove(nameof(Product.ExternalProductId));
            ModelState.Remove(nameof(Product.AdvertiserId));
            ModelState.Remove(nameof(Product.AdvertiserName));
            ModelState.Remove(nameof(Product.LastSyncedAt));
            ModelState.Remove(nameof(Product.AffiliateProvider));

            ClearFeedMetadata(product);

            product.AffiliateProvider = null;
            product.Currency = "USD";

            ModelState.Remove(nameof(Product.Currency));

            // Awin products must be created
            // through the import service.

            if (product.ProductType == "AwinAffiliate")
            {
                ModelState.AddModelError(
                    nameof(Product.ProductType),
                    "Please use Import Awin to create Awin products.");
            }

            NormalizePrices(product);

            ValidateProduct(product);

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync();

                return View(product);
            }

            product.ProductId = 0;
            product.CreatedAt = DateTime.UtcNow;
            product.UpdatedAt = null;

            _context.Products.Add(product);

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Product added successfully.";

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // EDIT - GET
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var product = await _context.Products.FindAsync(id);

            if (product == null)
            {
                return NotFound();
            }

            await LoadCategoriesAsync();

            return View(product);
        }

        // ==========================================
        // EDIT - POST
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(
            int id,
            Product product)
        {
            if (id != product.ProductId)
            {
                return NotFound();
            }

            var existingProduct =
                await _context.Products.FindAsync(id);

            if (existingProduct == null)
            {
                return NotFound();
            }

            ModelState.Remove(nameof(Product.CreatedAt));
            ModelState.Remove(nameof(Product.UpdatedAt));

            ModelState.Remove(nameof(Product.ExternalProductId));
            ModelState.Remove(nameof(Product.AdvertiserId));
            ModelState.Remove(nameof(Product.AdvertiserName));
            ModelState.Remove(nameof(Product.LastSyncedAt));
            ModelState.Remove(nameof(Product.AffiliateProvider));

            // ======================================
            // PROTECT AWIN TECHNICAL IDENTIFIERS
            // ======================================

            if (existingProduct.ProductType == "AwinAffiliate")
            {
                product.ProductType = "AwinAffiliate";
                product.AffiliateProvider = "Awin";

                product.ExternalProductId =
                    existingProduct.ExternalProductId;

                product.AdvertiserId =
                    existingProduct.AdvertiserId;

                product.AdvertiserName =
                    existingProduct.AdvertiserName;

                product.LastSyncedAt =
                    existingProduct.LastSyncedAt;

                product.RequiresShipping = false;

                ModelState.Remove(nameof(Product.ProductType));

                // Preserve existing values only when
                // the form does not submit the field.

                if (!Request.Form.ContainsKey(
                    nameof(Product.Price)))
                {
                    product.Price =
                        existingProduct.Price;

                    ModelState.Remove(nameof(Product.Price));
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.SalePrice)))
                {
                    product.SalePrice =
                        existingProduct.SalePrice;

                    ModelState.Remove(nameof(Product.SalePrice));
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.Currency)))
                {
                    product.Currency =
                        existingProduct.Currency;

                    ModelState.Remove(nameof(Product.Currency));
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.Brand)))
                {
                    product.Brand =
                        existingProduct.Brand;

                    ModelState.Remove(nameof(Product.Brand));
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.Availability)))
                {
                    product.Availability =
                        existingProduct.Availability;

                    ModelState.Remove(nameof(Product.Availability));
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.AffiliateUrl)))
                {
                    product.AffiliateUrl =
                        existingProduct.AffiliateUrl;

                    ModelState.Remove(nameof(Product.AffiliateUrl));
                }
            }
            else
            {
                // Local and Amazon products cannot
                // become imported Awin products.

                if (product.ProductType == "AwinAffiliate")
                {
                    ModelState.AddModelError(
                        nameof(Product.ProductType),
                        "Awin products must be created through the import service.");
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.RequiresShipping)))
                {
                    product.RequiresShipping =
                        existingProduct.RequiresShipping;
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.SalePrice)))
                {
                    product.SalePrice =
                        existingProduct.SalePrice;

                    ModelState.Remove(nameof(Product.SalePrice));
                }

                if (!Request.Form.ContainsKey(
                    nameof(Product.Brand)))
                {
                    product.Brand =
                        existingProduct.Brand;
                }
            }

            // ======================================
            // NORMALIZE AND VALIDATE PRICES
            // ======================================

            NormalizePrices(product);

            ValidateProduct(product);

            if (!ModelState.IsValid)
            {
                await LoadCategoriesAsync();

                return View(product);
            }

            // ======================================
            // UPDATE PRODUCT INFORMATION
            // ======================================

            existingProduct.Title =
                product.Title;

            existingProduct.Category =
                product.Category;

            existingProduct.ShortDescription =
                product.ShortDescription;

            existingProduct.Description =
                product.Description;

            existingProduct.Price =
                product.Price;

            existingProduct.ImageUrl =
                product.ImageUrl;

            // Preserve additional images when
            // their fields are not submitted.

            if (Request.Form.ContainsKey(
                nameof(Product.ImageUrl2)))
            {
                existingProduct.ImageUrl2 =
                    product.ImageUrl2;
            }

            if (Request.Form.ContainsKey(
                nameof(Product.ImageUrl3)))
            {
                existingProduct.ImageUrl3 =
                    product.ImageUrl3;
            }

            if (Request.Form.ContainsKey(
                nameof(Product.ImageUrl4)))
            {
                existingProduct.ImageUrl4 =
                    product.ImageUrl4;
            }

            existingProduct.StockQuantity =
                product.StockQuantity;

            existingProduct.IsPublished =
                product.IsPublished;

            existingProduct.ProductType =
                product.ProductType;

            existingProduct.AffiliateUrl =
                product.AffiliateUrl?.Trim();

            existingProduct.AffiliateProvider =
                product.AffiliateProvider;

            // ======================================
            // UPDATE AWIN PRODUCT INFORMATION
            // ======================================

            if (existingProduct.ProductType == "AwinAffiliate")
            {
                existingProduct.SalePrice =
                    product.SalePrice;

                existingProduct.Currency =
                    product.Currency;

                existingProduct.Brand =
                    product.Brand;

                existingProduct.Availability =
                    product.Availability;

                // ExternalProductId, AdvertiserId,
                // AdvertiserName and LastSyncedAt
                // remain unchanged.
            }
            else
            {
                ClearFeedMetadata(existingProduct);

                existingProduct.Brand =
                    product.Brand;

                if (existingProduct.ProductType == "AmazonAffiliate")
                {
                    existingProduct.SalePrice = null;
                }
                else
                {
                    existingProduct.SalePrice =
                        product.SalePrice;
                }
            }

            // ======================================
            // SHIPPING INFORMATION
            // ======================================

            if (Request.Form.ContainsKey(
                nameof(Product.RequiresShipping)))
            {
                existingProduct.RequiresShipping =
                    product.RequiresShipping;
            }

            // Partner sellers handle shipping.

            if (existingProduct.ProductType == "AmazonAffiliate" ||
                existingProduct.ProductType == "AwinAffiliate")
            {
                existingProduct.RequiresShipping = false;
                existingProduct.StockQuantity = null;
            }

            if (!existingProduct.RequiresShipping)
            {
                existingProduct.WeightOz = null;
                existingProduct.LengthIn = null;
                existingProduct.WidthIn = null;
                existingProduct.HeightIn = null;
            }
            else
            {
                if (Request.Form.ContainsKey(
                    nameof(Product.WeightOz)))
                {
                    existingProduct.WeightOz =
                        product.WeightOz;
                }

                if (Request.Form.ContainsKey(
                    nameof(Product.LengthIn)))
                {
                    existingProduct.LengthIn =
                        product.LengthIn;
                }

                if (Request.Form.ContainsKey(
                    nameof(Product.WidthIn)))
                {
                    existingProduct.WidthIn =
                        product.WidthIn;
                }

                if (Request.Form.ContainsKey(
                    nameof(Product.HeightIn)))
                {
                    existingProduct.HeightIn =
                        product.HeightIn;
                }
            }

            existingProduct.UpdatedAt =
                DateTime.UtcNow;

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Product updated successfully.";

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // DELETE - GET
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Delete(int id)
        {
            var product = await _context.Products
                .FirstOrDefaultAsync(p =>
                    p.ProductId == id);

            if (product == null)
            {
                return NotFound();
            }

            return View(product);
        }

        // ==========================================
        // DELETE - POST
        // ==========================================

        [HttpPost, ActionName("Delete")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id)
        {
            var product =
                await _context.Products.FindAsync(id);

            if (product == null)
            {
                return NotFound();
            }

            _context.Products.Remove(product);

            await _context.SaveChangesAsync();

            TempData["SuccessMessage"] =
                "Product deleted successfully.";

            return RedirectToAction(nameof(Index));
        }
    }
}
