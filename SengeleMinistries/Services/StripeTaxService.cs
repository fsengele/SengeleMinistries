
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Stripe;
using Stripe.Tax;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SengeleMinistries.Services
{
    public class StripeTaxService
    {
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public StripeTaxService(
            IConfiguration configuration,
            IWebHostEnvironment environment)
        {
            _configuration = configuration;
            _environment = environment;
        }

        // ==========================================
        // CALCULATE SALES TAX
        // ==========================================

        public async Task<Calculation> CalculateTaxAsync(
            string address,
            string city,
            string state,
            string zipCode,
            IEnumerable<TaxProduct> products,
            decimal shippingAmount,
            CancellationToken cancellationToken = default)
        {
            var secretKey =
                _configuration["StripeShop:SecretKey"]?.Trim();

            if (string.IsNullOrWhiteSpace(secretKey))
            {
                throw new InvalidOperationException(
                    "Stripe Shop secret key is missing.");
            }

            // ==========================================
            // VALIDATE STRIPE ENVIRONMENT
            // STANDARD AND RESTRICTED API KEYS
            // ==========================================

            bool isLiveKey =
                secretKey.StartsWith(
                    "sk_live_",
                    StringComparison.Ordinal) ||
                secretKey.StartsWith(
                    "rk_live_",
                    StringComparison.Ordinal);

            bool isTestKey =
                secretKey.StartsWith(
                    "sk_test_",
                    StringComparison.Ordinal) ||
                secretKey.StartsWith(
                    "rk_test_",
                    StringComparison.Ordinal);

            if (_environment.IsProduction())
            {
                if (!isLiveKey)
                {
                    throw new InvalidOperationException(
                        "Stripe live secret or restricted key is required in production.");
                }
            }
            else
            {
                if (!isTestKey)
                {
                    throw new InvalidOperationException(
                        "Stripe test secret or restricted key is required outside production.");
                }
            }

            // ==========================================
            // VALIDATE CUSTOMER ADDRESS
            // ==========================================

            if (string.IsNullOrWhiteSpace(address) ||
                string.IsNullOrWhiteSpace(city) ||
                string.IsNullOrWhiteSpace(state) ||
                string.IsNullOrWhiteSpace(zipCode))
            {
                throw new ArgumentException(
                    "A complete shipping address is required.");
            }

            if (products == null)
            {
                throw new ArgumentNullException(nameof(products));
            }

            if (shippingAmount < 0 ||
                shippingAmount != decimal.Round(shippingAmount, 2))
            {
                throw new ArgumentException(
                    "Invalid shipping amount.");
            }

            // ==========================================
            // PREPARE PRODUCT LINE ITEMS
            // ==========================================

            var lineItems =
                new List<CalculationLineItemOptions>();

            foreach (var product in products)
            {
                if (product.UnitPrice <= 0 ||
                    product.Quantity <= 0 ||
                    product.UnitPrice !=
                        decimal.Round(product.UnitPrice, 2))
                {
                    throw new ArgumentException(
                        "Invalid product price or quantity.");
                }

                if (string.IsNullOrWhiteSpace(product.Reference))
                {
                    throw new ArgumentException(
                        "Product reference is required.");
                }

                if (string.IsNullOrWhiteSpace(product.TaxCode))
                {
                    throw new ArgumentException(
                        "Product tax code is required.");
                }

                lineItems.Add(new CalculationLineItemOptions
                {
                    Amount = ToCents(
                        product.UnitPrice * product.Quantity),

                    Quantity = product.Quantity,

                    Reference = product.Reference.Trim(),

                    TaxCode = product.TaxCode.Trim(),

                    TaxBehavior = "exclusive"
                });
            }

            if (lineItems.Count == 0)
            {
                throw new InvalidOperationException(
                    "No products available for tax calculation.");
            }

            if (lineItems.Select(x => x.Reference)
                .Distinct(StringComparer.Ordinal)
                .Count() != lineItems.Count)
            {
                throw new InvalidOperationException(
                    "Product references must be unique.");
            }

            // ==========================================
            // STRIPE TAX CALCULATION OPTIONS
            // ==========================================

            var options = new CalculationCreateOptions
            {
                Currency = "usd",

                CustomerDetails =
                    new CalculationCustomerDetailsOptions
                    {
                        Address = new AddressOptions
                        {
                            Line1 = address.Trim(),

                            City = city.Trim(),

                            State = state.Trim()
                                .ToUpperInvariant(),

                            PostalCode = zipCode.Trim(),

                            Country = "US"
                        },

                        AddressSource = "shipping"
                    },

                LineItems = lineItems
            };

            // ==========================================
            // SHIPPING TAX
            // ==========================================

            if (shippingAmount > 0)
            {
                options.ShippingCost =
                    new CalculationShippingCostOptions
                    {
                        Amount = ToCents(shippingAmount),

                        TaxCode = "txcd_92010001",

                        TaxBehavior = "exclusive"
                    };
            }

            // ==========================================
            // CREATE STRIPE TAX CALCULATION
            // ==========================================

            var stripeClient =
                new StripeClient(secretKey);

            var calculationService =
                new CalculationService(stripeClient);

            return await calculationService.CreateAsync(
                options,
                cancellationToken: cancellationToken);
        }

        // ==========================================
        // CONVERT USD TO CENTS
        // ==========================================

        private static long ToCents(decimal amount)
        {
            return checked((long)Math.Round(
                amount * 100m,
                0,
                MidpointRounding.AwayFromZero));
        }

        // ==========================================
        // TAX PRODUCT MODEL
        // ==========================================

        public class TaxProduct
        {
            public string Reference { get; set; } =
                string.Empty;

            public decimal UnitPrice { get; set; }

            public int Quantity { get; set; }

            public string TaxCode { get; set; } =
                string.Empty;
        }
    }
}
