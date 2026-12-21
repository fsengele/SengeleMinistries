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
        private readonly IndexNowService _indexNowService;

        public ProductsController(
            ApplicationDbContext context,
            AwinProductService awinProductService,
            IndexNowService indexNowService)
        {
            _context = context;
            _awinProductService = awinProductService;
            _indexNowService = indexNowService;
        }

        // ==========================================
        // INDEXNOW AUTOMATIC NOTIFICATION
        // ==========================================

        private async Task NotifyIndexNowAsync(int productId)
        {
            if (productId <= 0)
            {
                return;
            }

            try
            {
                string productUrl =
                    $"https://www.sengeleministries.com/Shop/Details/{productId}";

                await _indexNowService.SubmitUrlAsync(productUrl);
            }
            catch (Exception ex)
            {
                HttpContext.RequestServices
                    .GetRequiredService<ILogger<ProductsController>>()
                    .LogWarning(
                        ex,
                        "IndexNow notification failed for product {ProductId}.",
                        productId);
            }
        }

        // ==========================================
        // ENGLISH / FRENCH TRANSLATION
        // ==========================================

        private static string T(string english, string french)
        {
            return CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr"
                ? french
                : english;
        }

        // ==========================================
        // INDEX
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var products = await _context.Products
                .AsNoTracking()
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.ProductId)
                .ToListAsync();

            ViewData["AwinPartners"] =
                _awinProductService.GetConfiguredPartners();

            ViewData["SelectedPartner"] =
                TempData["SelectedPartner"]?.ToString()
                ?? "All";

            ViewData["SelectedAudience"] =
                TempData["SelectedAudience"]?.ToString()
                ?? "All";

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
        // VALIDATE AWIN IMPORT SELECTION
        // ==========================================

        private bool ValidateImportSelection(
            ref string partner,
            ref string audience)
        {
            partner = string.IsNullOrWhiteSpace(partner)
                ? "All"
                : partner.Trim();

            audience = string.IsNullOrWhiteSpace(audience)
                ? "All"
                : audience.Trim();

            var partners =
                _awinProductService.GetConfiguredPartners();

            if (partners.Count == 0)
            {
                TempData["ErrorMessage"] = T(
                    "No Awin partners are configured.",
                    "Aucun partenaire Awin n'est configuré.");

                return false;
            }

            if (!partner.Equals(
                "All",
                StringComparison.OrdinalIgnoreCase))
            {
                string selectedPartner = partner;

                var configuredPartner =
                    partners.FirstOrDefault(p =>
                        p.Equals(
                            selectedPartner,
                            StringComparison.OrdinalIgnoreCase));

                if (configuredPartner == null)
                {
                    TempData["ErrorMessage"] = T(
                        "Please select a valid Awin partner.",
                        "Veuillez sélectionner un partenaire Awin valide.");

                    return false;
                }

                partner = configuredPartner;
            }
            else
            {
                partner = "All";
            }

            audience = audience.ToLowerInvariant() switch
            {
                "all" or "tous" => "All",

                "men" or "hommes" => "Men",

                "women" or "femmes" => "Women",

                "kids" or "children" or "enfants" => "Kids",

                _ => "Invalid"
            };

            if (audience == "Invalid")
            {
                TempData["ErrorMessage"] = T(
                    "Please select a valid audience.",
                    "Veuillez sélectionner un public valide.");

                return false;
            }

            // Audience filters currently apply to Dream Pairs.

            if (audience != "All" &&
                !partner.Equals(
                    "DreamPairs",
                    StringComparison.OrdinalIgnoreCase))
            {
                TempData["ErrorMessage"] = T(
                    "Select Dream Pairs to import products for men, women or children.",
                    "Sélectionnez Dream Pairs pour importer des produits pour hommes, femmes ou enfants.");

                return false;
            }

            return true;
        }

        // ==========================================
        // IMPORT 5 TEST PRODUCTS
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImportAwin(
            CancellationToken cancellationToken,
            string partner = "All",
            string audience = "All")
        {
            if (!ValidateImportSelection(
                ref partner,
                ref audience))
            {
                return RedirectToAction(nameof(Index));
            }

            TempData["SelectedPartner"] = partner;
            TempData["SelectedAudience"] = audience;

            try
            {
                int importedCount =
                    await _awinProductService
                        .ImportSelectedProductsAsync(
                            partner,
                            audience,
                            5,
                            cancellationToken);

                if (importedCount == 0)
                {
                    TempData["ErrorMessage"] = T(
                        "No eligible products were found for this selection.",
                        "Aucun produit admissible n'a été trouvé pour cette sélection.");
                }
                else
                {
                    TempData["SuccessMessage"] = T(
                        $"{importedCount} Awin product(s) imported or updated successfully.",
                        $"{importedCount} produit(s) Awin importé(s) ou actualisé(s) avec succès.");
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] = T(
                    "Awin import failed. Some products may already have been saved. Please check the application logs.",
                    "L'importation Awin a échoué. Certains produits peuvent déjà avoir été enregistrés. Veuillez consulter les journaux de l'application.");
            }

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // FULL CATALOG IMPORT
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ImportFullAwin(
            CancellationToken cancellationToken,
            string partner = "All",
            string audience = "All")
        {
            if (!ValidateImportSelection(
                ref partner,
                ref audience))
            {
                return RedirectToAction(nameof(Index));
            }

            TempData["SelectedPartner"] = partner;
            TempData["SelectedAudience"] = audience;

            // Protect the database until Dream Pairs
            // full-catalog variant grouping is ready.

            if (partner.Equals(
                    "DreamPairs",
                    StringComparison.OrdinalIgnoreCase) ||
                partner.Equals(
                    "All",
                    StringComparison.OrdinalIgnoreCase) &&
                _awinProductService
                    .GetConfiguredPartners()
                    .Any(p => p.Equals(
                        "DreamPairs",
                        StringComparison.OrdinalIgnoreCase)))
            {
                TempData["ErrorMessage"] = T(
                    "Full Dream Pairs import is temporarily disabled to prevent duplicate shoe variants. Please use the test import.",
                    "L'importation complète de Dream Pairs est temporairement désactivée pour éviter les variantes répétées. Veuillez utiliser l'importation de test.");

                return RedirectToAction(nameof(Index));
            }

            try
            {
                int importedCount =
                    await _awinProductService
                        .ImportSelectedProductsAsync(
                            partner,
                            audience,
                            int.MaxValue,
                            cancellationToken);

                if (importedCount == 0)
                {
                    TempData["ErrorMessage"] = T(
                        "No eligible products were found.",
                        "Aucun produit admissible n'a été trouvé.");
                }
                else
                {
                    TempData["SuccessMessage"] = T(
                        $"{importedCount} Awin product(s) imported or updated. New products remain unpublished.",
                        $"{importedCount} produit(s) Awin importé(s) ou actualisé(s). Les nouveaux produits restent non publiés.");
                }
            }
            catch (OperationCanceledException)
                when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception)
            {
                TempData["ErrorMessage"] = T(
                    "Full catalog import failed. Some products may already have been saved. Please check the application logs.",
                    "L'importation complète a échoué. Certains produits peuvent déjà avoir été enregistrés. Veuillez consulter les journaux de l'application.");
            }

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // AMAZON LINK VALIDATION
        // ==========================================

        private static bool IsValidAmazonLink(string? link)
        {
            if (string.IsNullOrWhiteSpace(link) ||
                link.Length > 2000)
            {
                return false;
            }

            if (!Uri.TryCreate(
                link.Trim(),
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

            if (host == "link.amazon" ||
                host == "amzn.to")
            {
                return true;
            }

            string[] amazonDomains =
            {
                "amazon.com",
                "amazon.ca",
                "amazon.co.uk",
                "amazon.fr",
                "amazon.com.be",
                "amazon.de",
                "amazon.it",
                "amazon.es",
                "amazon.nl"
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
            if (string.IsNullOrWhiteSpace(link) ||
                link.Length > 2000)
            {
                return false;
            }

            if (!Uri.TryCreate(
                link.Trim(),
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

        // ==========================================
        // DECIMAL PRICE PARSING
        // ==========================================

        private static bool TryParsePrice(
            string? value,
            out decimal result)
        {
            result = 0;

            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string normalized = value.Trim();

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
            {
                return;
            }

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
                        T(
                            "Please enter a valid price, such as 569, 569.99 or 569,99.",
                            "Veuillez saisir un prix valide, par exemple 569, 569.99 ou 569,99."));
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
                        T(
                            "Please enter a valid sale price.",
                            "Veuillez saisir un prix promotionnel valide."));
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
        // VALIDATE SALE PRICE
        // ==========================================

        private void ValidateSalePrice(Product product)
        {
            if (product.SalePrice.HasValue &&
                (product.SalePrice.Value <= 0 ||
                 product.SalePrice.Value >= product.Price ||
                 decimal.Round(product.SalePrice.Value, 2) !=
                 product.SalePrice.Value))
            {
                ModelState.AddModelError(
                    nameof(Product.SalePrice),
                    T(
                        "Sale price must be positive and lower than the regular price.",
                        "Le prix promotionnel doit être positif et inférieur au prix normal."));
            }
        }

        // ==========================================
        // PRODUCT VALIDATION
        // ==========================================

        private void ValidateProduct(Product product)
        {
            if (product.ProductType == "OwnProduct")
            {
                if (string.IsNullOrWhiteSpace(product.Condition))
                {
                    ModelState.AddModelError(
                        nameof(Product.Condition),
                        T(
                            "Please select the product condition.",
                            "Veuillez sélectionner l'état du produit."));
                }
            }
            else
            {
                product.Condition = null;
                ModelState.Remove(nameof(Product.Condition));
            }
            if (string.IsNullOrWhiteSpace(product.Title))
            {
                ModelState.AddModelError(
                    nameof(Product.Title),
                    T(
                        "Title is required.",
                        "Le titre est obligatoire."));
            }

            if (string.IsNullOrWhiteSpace(product.Category))
            {
                ModelState.AddModelError(
                    nameof(Product.Category),
                    T(
                        "Category is required.",
                        "La catégorie est obligatoire."));
            }

            if (product.ProductType != "OwnProduct" &&
                product.ProductType != "AmazonAffiliate" &&
                product.ProductType != "AwinAffiliate")
            {
                ModelState.AddModelError(
                    nameof(Product.ProductType),
                    T(
                        "Please select a valid product type.",
                        "Veuillez sélectionner un type de produit valide."));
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
                        T(
                            "Please enter a valid price between 0 and 1000000 with no more than two decimal places.",
                            "Veuillez saisir un prix entre 0 et 1000000 avec deux décimales maximum."));
                }

                ValidateSalePrice(product);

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
                        T(
                            "Amazon affiliate link is required.",
                            "Le lien affilié Amazon est obligatoire."));
                }
                else if (!IsValidAmazonLink(
                    product.AffiliateUrl))
                {
                    ModelState.AddModelError(
                        nameof(Product.AffiliateUrl),
                        T(
                            "Please enter a valid Amazon HTTPS link.",
                            "Veuillez saisir un lien Amazon HTTPS valide."));
                }

                product.AffiliateProvider = "Amazon";

                ClearFeedMetadata(product);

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
                        T(
                            "Awin affiliate link is required.",
                            "Le lien affilié Awin est obligatoire."));
                }
                else if (!IsValidAwinLink(
                    product.AffiliateUrl))
                {
                    ModelState.AddModelError(
                        nameof(Product.AffiliateUrl),
                        T(
                            "Please enter a valid Awin HTTPS tracking link.",
                            "Veuillez saisir un lien de suivi Awin HTTPS valide."));
                }

                product.AffiliateProvider = "Awin";

                if (product.Price <= 0 ||
                    product.Price > 1000000 ||
                    decimal.Round(product.Price, 2) != product.Price)
                {
                    ModelState.AddModelError(
                        nameof(Product.Price),
                        T(
                            "A valid Awin product price is required.",
                            "Un prix valide est obligatoire pour ce produit Awin."));
                }

                ValidateSalePrice(product);

                if (!string.Equals(
                    product.Currency,
                    "USD",
                    StringComparison.OrdinalIgnoreCase))
                {
                    ModelState.AddModelError(
                        nameof(Product.Currency),
                        T(
                            "Only USD prices are supported at this time.",
                            "Seuls les prix en dollars américains sont actuellement pris en charge."));
                }

                product.Currency = "USD";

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
                        T(
                            "Please select a valid availability status.",
                            "Veuillez sélectionner un statut de disponibilité valide."));
                }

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

            if (product.ProductType == "AwinAffiliate")
            {
                ModelState.AddModelError(
                    nameof(Product.ProductType),
                    T(
                        "Please use Import Awin to create Awin products.",
                        "Veuillez utiliser l'importation Awin pour créer des produits Awin."));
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

            // ======================================
            // INDEXNOW - NEW PUBLISHED PRODUCT
            // ======================================

            if (product.IsPublished)
            {
                await NotifyIndexNowAsync(
                    product.ProductId);
            }

            TempData["SuccessMessage"] = T(
                "Product added successfully.",
                "Produit ajouté avec succès.");

            return RedirectToAction(nameof(Index));
        }

        // ==========================================
        // EDIT - GET
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Edit(int id)
        {
            var product =
                await _context.Products.FindAsync(id);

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

            // Remember previous publication status.

            bool wasPublished =
                existingProduct.IsPublished;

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
                if (product.ProductType == "AwinAffiliate")
                {
                    ModelState.AddModelError(
                        nameof(Product.ProductType),
                        T(
                            "Awin products must be created through the import service.",
                            "Les produits Awin doivent être créés par le service d'importation."));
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

            existingProduct.Condition =
                product.Condition;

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
            }
            else
            {
                ClearFeedMetadata(existingProduct);

                existingProduct.Brand =
                    product.Brand;

                existingProduct.SalePrice =
                    existingProduct.ProductType == "AmazonAffiliate"
                        ? null
                        : product.SalePrice;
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

            // ======================================
            // DETECT PUBLIC PRODUCT CHANGES
            // ======================================

            _context.ChangeTracker.DetectChanges();

            bool publicProductChanged =
                _context.Entry(existingProduct)
                    .Properties
                    .Any(p =>
                        p.IsModified &&
                        p.Metadata.Name != nameof(Product.UpdatedAt) &&
                        p.Metadata.Name != nameof(Product.LastSyncedAt));

            await _context.SaveChangesAsync();

            // ======================================
            // INDEXNOW - UPDATED OR UNPUBLISHED
            // ======================================

            if ((wasPublished || existingProduct.IsPublished) &&
                publicProductChanged)
            {
                await NotifyIndexNowAsync(
                    existingProduct.ProductId);
            }

            TempData["SuccessMessage"] = T(
                "Product updated successfully.",
                "Produit actualisé avec succès.");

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

            // Remember product information before deletion.

            bool wasPublished =
                product.IsPublished;

            int deletedProductId =
                product.ProductId;

            _context.Products.Remove(product);

            await _context.SaveChangesAsync();

            // ======================================
            // INDEXNOW - DELETED PUBLIC PRODUCT
            // ======================================

            if (wasPublished)
            {
                await NotifyIndexNowAsync(
                    deletedProductId);
            }

            TempData["SuccessMessage"] = T(
                "Product deleted successfully.",
                "Produit supprimé avec succès.");

            return RedirectToAction(nameof(Index));
        }
    }
}