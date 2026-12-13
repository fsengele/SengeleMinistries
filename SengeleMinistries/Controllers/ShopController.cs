
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SengeleMinistries.Controllers
{
    public class ShopController : Controller
    {
        private readonly ApplicationDbContext _db;

        // =====================================================
        // DEFAULT SHOP CATEGORIES
        // =====================================================

        private static readonly string[] DefaultCategories =
        {
            "Books",
            "Teachings",
            "EventCollections",
            "Apparel",
            "Electronics",
            "Home & Garden",
            "Furniture",
            "Bathroom & Kitchen",
            "Hardware",
            "Hardware & Tools",
            "Computers & Accessories",
            "Health & Beauty",
            "Sports & Outdoors",
            "Shoes & Accessories",
            "Office & School Supplies",
            "Automotive",
            "Home Appliances",
            "Kitchen Appliances",
            "Lighting",
            "Jewelry & Watches",
            "Toys & Games",
            "Baby Products",
            "Pet Supplies",
            "Other"
        };

        // =====================================================
        // CONSTRUCTOR
        // =====================================================

        public ShopController(ApplicationDbContext db)
        {
            _db = db;
        }

        // =====================================================
        // PUBLIC PRODUCT QUERY
        // Only published products are visible.
        //
        // Supports:
        // - Sengele Ministries
        // - Amazon
        // - Awin
        // - Future affiliate providers
        // =====================================================

        private IQueryable<Product> PublishedProducts()
        {
            return _db.Products
                .AsNoTracking()
                .Where(p => p.IsPublished);
        }

        // =====================================================
        // SHOP - ALL PUBLISHED PRODUCTS
        // GET: /Shop
        // =====================================================

        public async Task<IActionResult> Index(
            CancellationToken cancellationToken)
        {
            var products = await PublishedProducts()
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.ProductId)
                .ToListAsync(cancellationToken);

            await LoadCategoriesAsync(cancellationToken);

            return View(products);
        }

        // =====================================================
        // SHOP - PRODUCTS BY CATEGORY
        // GET: /Shop/Category?category=Books
        //
        // Default categories remain accessible even when
        // they do not contain any published products.
        // =====================================================

        public async Task<IActionResult> Category(
            string? category,
            CancellationToken cancellationToken)
        {
            // Validate the requested category.

            if (string.IsNullOrWhiteSpace(category))
            {
                return RedirectToAction(nameof(Index));
            }

            category = category.Trim();

            if (category.Length > 100)
            {
                return RedirectToAction(nameof(Index));
            }

            // Load default and dynamic public categories.

            var categories = await GetCategoriesAsync(
                cancellationToken);

            // Find the original category name.
            // Category matching is case-insensitive.

            var selectedCategory = categories
                .FirstOrDefault(c =>
                    string.Equals(
                        c,
                        category,
                        StringComparison.OrdinalIgnoreCase));

            // Reject unknown categories.

            if (selectedCategory == null)
            {
                return RedirectToAction(nameof(Index));
            }

            // Load only published products.
            // An empty category returns an empty product list
            // instead of redirecting to the main shop.

            var products = await PublishedProducts()
                .Where(p =>
                    p.Category != null &&
                    p.Category.ToUpper() ==
                    selectedCategory.ToUpper())
                .OrderByDescending(p => p.CreatedAt)
                .ThenByDescending(p => p.ProductId)
                .ToListAsync(cancellationToken);

            // Send category information to the view.

            ViewData["Category"] = selectedCategory;

            ViewData["Categories"] = categories;

            ViewData["ProductCount"] = products.Count;

            ViewData["IsEmptyCategory"] =
                products.Count == 0;

            return View(products);
        }

        // =====================================================
        // SHOP - PRODUCT DETAILS
        // GET: /Shop/Details/5
        // =====================================================

        public async Task<IActionResult> Details(
            int id,
            CancellationToken cancellationToken)
        {
            // Validate the product ID.

            if (id <= 0)
            {
                return NotFound();
            }

            // Never expose unpublished products.

            var product = await PublishedProducts()
                .FirstOrDefaultAsync(
                    p => p.ProductId == id,
                    cancellationToken);

            if (product == null)
            {
                return NotFound();
            }

            // Preserve the existing product details view.
            // Affiliate links, prices, availability and
            // provider-specific buttons remain in the view.

            return View(product);
        }

        // =====================================================
        // GET ALL PUBLIC SHOP CATEGORIES
        //
        // Combines:
        // 1. Default categories
        // 2. Categories from published products
        //
        // Draft products remain private.
        // =====================================================

        private async Task<List<string>> GetCategoriesAsync(
            CancellationToken cancellationToken)
        {
            var databaseCategories = await PublishedProducts()
                .Where(p =>
                    p.Category != null &&
                    p.Category != "")
                .Select(p => p.Category)
                .Distinct()
                .ToListAsync(cancellationToken);

            var categories = DefaultCategories
                .Concat(databaseCategories)
                .Where(c =>
                    !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)

                // Ministry categories appear first.
                // Other categories follow alphabetically.
                // The Other category appears last.

                .OrderBy(c => GetCategoryPriority(c))
                .ThenBy(
                    c => c,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

            return categories;
        }

        // =====================================================
        // CATEGORY DISPLAY PRIORITY
        // =====================================================

        private static int GetCategoryPriority(string category)
        {
            return category.ToLowerInvariant() switch
            {
                "books" => 0,
                "teachings" => 1,
                "eventcollections" => 2,
                "apparel" => 3,
                "other" => 5,
                _ => 4
            };
        }

        // =====================================================
        // LOAD CATEGORIES FOR PUBLIC VIEWS
        // =====================================================

        private async Task LoadCategoriesAsync(
            CancellationToken cancellationToken)
        {
            ViewData["Categories"] =
                await GetCategoriesAsync(cancellationToken);
        }
    }
}
