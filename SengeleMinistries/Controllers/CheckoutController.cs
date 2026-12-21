
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Stripe;

namespace SengeleMinistries.Controllers
{
    [Authorize]
    public class CheckoutController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IEmailSender _emailSender;
        private readonly ShippoService _shippoService;

        private readonly StripeTaxService _stripeTaxService;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public CheckoutController(
              ApplicationDbContext context,
              IEmailSender emailSender,
              ShippoService shippoService,
              StripeTaxService stripeTaxService,
              IConfiguration configuration,
              IWebHostEnvironment environment)
        {
            _context = context;
            _emailSender = emailSender;
            _shippoService = shippoService;
            _stripeTaxService = stripeTaxService;
            _configuration = configuration;
            _environment = environment;
        }

        // ==========================================
        // LANGUAGE
        // ==========================================

        private static string T(string english, string french)
        {
            return CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr"
                ? french
                : english;
        }

        // ==========================================
        // CHECKOUT PAGE
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Index()
        {
            var memberId = GetMemberId();

            if (memberId == null)
            {
                return RedirectToAction("Login", "Member");
            }

            var member = await _context.Members
                .AsNoTracking()
                .FirstOrDefaultAsync(m =>
                    m.Id == memberId.Value);

            if (member == null)
            {
                return RedirectToAction("Login", "Member");
            }

            var cart = await GetCartAsync(memberId.Value);

            if (cart.Count == 0)
            {
                TempData["CartError"] = T(
                    "Your shopping cart is empty or unavailable.",
                    "Votre panier est vide ou indisponible.");

                return RedirectToAction("Index", "Cart");
            }

            decimal subtotal = cart.Sum(item => item.Total);

            var order = new Order
            {
                MemberId = member.Id,
                FirstName = member.FirstName,
                LastName = member.LastName,
                Email = member.Email,
                Subtotal = subtotal,
                ShippingAmount = 0m,
                TaxAmount = 0m,
                Total = subtotal
            };

            return View(order);
        }

        // ==========================================
        // SHIPPO SHIPPING RATES
        // DEVELOPMENT / PRODUCTION MODE
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> GetShippingRates(
            Order model,
            CancellationToken cancellationToken)
        {


            var apiKey = _configuration["Shippo:ApiKey"]?.Trim();

            if (string.IsNullOrWhiteSpace(apiKey) ||
                !apiKey.StartsWith(
                    (_environment.IsProduction() ? "shippo_live_" : "shippo_test_"),
                    StringComparison.Ordinal))
            {
                return StatusCode(503, new
                {
                    error = T(
                        "A valid Shippo API key is required.",
                        "Une clé API Shippo valide est nécessaire.")
                });
            }

            var memberId = GetMemberId();

            if (memberId == null)
            {
                return Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(model.Address) ||
                string.IsNullOrWhiteSpace(model.City) ||
                string.IsNullOrWhiteSpace(model.State) ||
                string.IsNullOrWhiteSpace(model.ZipCode) ||
                string.IsNullOrWhiteSpace(model.Phone) ||
                model.Address.Length > 250 ||
                model.City.Length > 100 ||
                model.State.Length > 50 ||
                model.ZipCode.Length > 20 ||
                model.Phone.Length > 30)
            {
                return BadRequest(new
                {
                    error = T(
                        "Please complete your shipping address.",
                        "Veuillez compléter votre adresse de livraison.")
                });
            }

            var member = await _context.Members
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    m => m.Id == memberId.Value,
                    cancellationToken);

            if (member == null)
            {
                return Unauthorized();
            }

            var cartItems = await _context.ShoppingCartItems
                .AsNoTracking()
                .Where(c => c.MemberId == memberId.Value)
                .ToListAsync(cancellationToken);

            if (cartItems.Count == 0)
            {
                return BadRequest(new
                {
                    error = T(
                        "Your shopping cart is empty.",
                        "Votre panier est vide.")
                });
            }

            var productIds = cartItems
                .Select(c => c.ProductId)
                .Distinct()
                .ToList();

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.ProductId))
                .ToListAsync(cancellationToken);

            var parcels = new List<object>();
            var taxProducts = new List<StripeTaxService.TaxProduct>();

            decimal subtotal = 0m;

            foreach (var group in cartItems.GroupBy(c => c.ProductId))
            {
                var product = products.FirstOrDefault(
                    p => p.ProductId == group.Key);

                if (product == null ||
                    !product.IsPublished ||
                    product.ProductType != "OwnProduct" ||
                    product.Currency != "USD" ||
                    product.Price <= 0 ||
                    decimal.Round(product.Price, 2) != product.Price ||
                    group.Any(c => c.Quantity <= 0))
                {
                    return BadRequest(new
                    {
                        error = T(
                            "Your cart contains an unavailable product.",
                            "Votre panier contient un produit indisponible.")
                    });
                }

                int quantity = group.Sum(c => c.Quantity);

                if (product.StockQuantity.HasValue &&
                    quantity > product.StockQuantity.Value)
                {
                    return BadRequest(new
                    {
                        error = T(
                            $"Insufficient stock for {product.Title}.",
                            $"Stock insuffisant pour {product.Title}.")
                    });
                }

                subtotal += product.Price * quantity;
                if (!product.RequiresShipping)
                {
                    return BadRequest(new
                    {
                        error = T(
                            "Digital product tax configuration is not ready.",
                            "La configuration fiscale des produits numériques n'est pas prête.")
                    });
                }

                taxProducts.Add(new StripeTaxService.TaxProduct
                {
                    Reference = product.ProductId.ToString(),
                    UnitPrice = product.Price,
                    Quantity = quantity,
                    TaxCode = "txcd_99999999"
                });

                // Digital products do not require shipping.

                if (!product.RequiresShipping)
                {
                    continue;
                }

                // Validate product weight and dimensions.

                if (!product.WeightOz.HasValue ||
                    !product.LengthIn.HasValue ||
                    !product.WidthIn.HasValue ||
                    !product.HeightIn.HasValue ||
                    product.WeightOz.Value <= 0 ||
                    product.LengthIn.Value <= 0 ||
                    product.WidthIn.Value <= 0 ||
                    product.HeightIn.Value <= 0)
                {
                    return BadRequest(new
                    {
                        error = T(
                            $"Shipping dimensions are missing for {product.Title}.",
                            $"Les dimensions de livraison sont manquantes pour {product.Title}.")
                    });
                }

                if (quantity > 20 - parcels.Count)
                {
                    return BadRequest(new
                    {
                        error = T(
                            "Please contact us for large shipments.",
                            "Veuillez nous contacter pour les envois volumineux.")
                    });
                }

                // One parcel per product unit.

                for (int i = 0; i < quantity; i++)
                {
                    parcels.Add(new
                    {
                        length = product.LengthIn.Value.ToString(
                            CultureInfo.InvariantCulture),

                        width = product.WidthIn.Value.ToString(
                            CultureInfo.InvariantCulture),

                        height = product.HeightIn.Value.ToString(
                            CultureInfo.InvariantCulture),

                        distance_unit = "in",

                        weight = product.WeightOz.Value.ToString(
                            CultureInfo.InvariantCulture),

                        mass_unit = "oz"
                    });
                }
            }

            // ======================================
            // DIGITAL PRODUCTS ONLY
            // ======================================

            if (parcels.Count == 0)
            {
                return Json(new
                {
                    success = true,
                    mode = _environment.IsProduction() ? "LIVE" : "TEST",
                    requiresShipping = false,
                    subtotal,
                    shippingAmount = 0m,
                    taxCalculated = false
                });
            }

            // ======================================
            // SENDER CONFIGURATION
            // ======================================

            var sender =
                _configuration.GetSection("Shippo:Sender");

            var requiredFields = new[]
            {
                "Name",
                "Street1",
                "City",
                "State",
                "Zip",
                "Country",
                "Phone"
            };

            foreach (var field in requiredFields)
            {
                if (string.IsNullOrWhiteSpace(sender[field]))
                {
                    return StatusCode(503, new
                    {
                        error = T(
                            "Shipping configuration is incomplete.",
                            "La configuration de livraison est incomplète.")
                    });
                }
            }

            var senderAddress = new
            {
                name = sender["Name"],
                street1 = sender["Street1"],
                city = sender["City"],
                state = sender["State"],
                zip = sender["Zip"],
                country = sender["Country"],
                phone = sender["Phone"]
            };

            // ======================================
            // CUSTOMER SHIPPING ADDRESS
            // ======================================

            var recipientAddress = new
            {
                name = $"{member.FirstName} {member.LastName}",
                street1 = model.Address.Trim(),
                city = model.City.Trim(),
                state = model.State.Trim().ToUpperInvariant(),
                zip = model.ZipCode.Trim(),
                country = "US",
                phone = model.Phone.Trim()
            };

            // ======================================
            // REQUEST SHIPPING RATES FROM SHIPPO
            // ======================================

            try
            {
                var result =
                    await _shippoService.GetShippingRatesAsync(
                        senderAddress,
                        recipientAddress,
                        parcels.ToArray(),
                        cancellationToken);

                if (!result.TryGetProperty(
                        "rates", out var rates) ||
                    rates.ValueKind != JsonValueKind.Array)
                {
                    return StatusCode(502, new
                    {
                        error = T(
                            "No shipping rates were returned.",
                            "Aucun tarif de livraison disponible.")
                    });
                }

                var availableRates = new List<object>();

                foreach (var rate in rates.EnumerateArray())
                {
                    string rateId =
                        rate.TryGetProperty("object_id", out var id)
                            ? id.ToString()
                            : "";

                    string provider =
                        rate.TryGetProperty("provider", out var carrier)
                            ? carrier.ToString()
                            : "";

                    string currency =
                        rate.TryGetProperty("currency", out var curr)
                            ? curr.ToString()
                            : "";

                    string amountText =
                        rate.TryGetProperty("amount", out var amountValue)
                            ? amountValue.ToString()
                            : "";

                    if (string.IsNullOrWhiteSpace(rateId) ||
                        currency != "USD" ||
                        !decimal.TryParse(
                            amountText,
                            NumberStyles.Number,
                            CultureInfo.InvariantCulture,
                            out decimal amount) ||
                        amount < 0 ||
                        decimal.Round(amount, 2) != amount)
                    {
                        continue;
                    }

                    string service = "";

                    if (rate.TryGetProperty(
                            "servicelevel", out var serviceLevel) &&
                        serviceLevel.ValueKind == JsonValueKind.Object &&
                        serviceLevel.TryGetProperty(
                            "name", out var serviceName))
                    {
                        service = serviceName.ToString();
                    }

                    string estimatedDays =
                        rate.TryGetProperty(
                            "estimated_days", out var days)
                            ? days.ToString()
                            : "";

                    var taxCalculation =
       await _stripeTaxService.CalculateTaxAsync(
           model.Address.Trim(),
           model.City.Trim(),
           model.State.Trim().ToUpperInvariant(),
           model.ZipCode.Trim(),
           taxProducts,
           amount,
           cancellationToken);

                    decimal taxAmount =
                        taxCalculation.TaxAmountExclusive / 100m;

                    decimal total =
                        taxCalculation.AmountTotal / 100m;

                    availableRates.Add(new
                    {
                        rateId,
                        provider,
                        service,
                        amount,
                        currency,
                        estimatedDays,
                        taxAmount,
                        total,
                        taxCalculationId = taxCalculation.Id
                    });
                }

                if (availableRates.Count == 0)
                {
                    return StatusCode(502, new
                    {
                        error = T(
                            "No valid shipping options are available.",
                            "Aucune option de livraison valide.")
                    });
                }

                return Json(new
                {
                    success = true,
                    mode = _environment.IsProduction() ? "LIVE" : "TEST",
                    requiresShipping = true,
                    subtotal,
                    taxCalculated = true,
                    rateCount = availableRates.Count,
                    rates = availableRates
                });
            }
            catch (StripeException)
            {
                return StatusCode(502, new
                {
                    error = T(
                        "Unable to calculate sales tax.",
                        "Impossible de calculer les taxes.")
                });
            }
            catch (HttpRequestException)
            {
                return StatusCode(502, new
                {
                    error = T(
                        "Unable to connect to Shippo.",
                        "Impossible de se connecter à Shippo.")
                });
            }
            catch (InvalidOperationException)
            {
                return StatusCode(503, new
                {
                    error = T(
                        "Shipping service configuration is invalid.",
                        "La configuration de livraison est invalide.")
                });
            }
            catch (JsonException)
            {
                return StatusCode(502, new
                {
                    error = T(
                        "Invalid shipping provider response.",
                        "Réponse invalide du service de livraison.")
                });
            }
            catch (OperationCanceledException)
                when (!cancellationToken.IsCancellationRequested)
            {
                return StatusCode(504, new
                {
                    error = T(
                        "The shipping request timed out.",
                        "Le délai de connexion a expiré.")
                });
            }
        }

        // ==========================================
        // PLACE ORDER
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult PlaceOrder(Order model)
        {
            return BadRequest(new
            {
                error = T(
                    "Please use the secure Stripe checkout.",
                    "Veuillez utiliser le paiement sécurisé Stripe.")
            });
        }

        // ==========================================
        // CREATE STRIPE SHOP PAYMENT
        // DEVELOPMENT / PRODUCTION MODE
        // ==========================================

        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CreateShopPayment(
            Order model,
            string shippingProvider,
            string shippingService,
            decimal expectedTotal,
            CancellationToken cancellationToken)
        {


            if (_environment.IsProduction() &&
                !_configuration.GetValue<bool>("StripeShop:EnableLiveCheckout"))
            {
                return StatusCode(503, new
                {
                    error = T("Online payment is temporarily unavailable.",
                        "Le paiement en ligne est temporairement indisponible.")
                });
            }

            var secretKey =
                _configuration["StripeShop:SecretKey"]?.Trim();

            if (string.IsNullOrWhiteSpace(secretKey) ||
                (_environment.IsProduction()
                    ? !(secretKey.StartsWith("sk_live_", StringComparison.Ordinal) ||
                        secretKey.StartsWith("rk_live_", StringComparison.Ordinal))
                    : !(secretKey.StartsWith("sk_test_", StringComparison.Ordinal) ||
                        secretKey.StartsWith("rk_test_", StringComparison.Ordinal))))
            {
                return StatusCode(503, new
                {
                    error = T(
                        "Stripe Shop payment is not configured.",
                        "Le paiement Stripe Shop n'est pas configuré.")
                });
            }

            var memberId = GetMemberId();

            if (memberId == null)
            {
                return Unauthorized();
            }

            var member = await _context.Members
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    m => m.Id == memberId.Value,
                    cancellationToken);

            if (member == null)
            {
                return Unauthorized();
            }

            if (string.IsNullOrWhiteSpace(shippingProvider) ||
                string.IsNullOrWhiteSpace(shippingService) ||
                expectedTotal <= 0 ||
                decimal.Round(expectedTotal, 2) != expectedTotal)
            {
                return BadRequest(new
                {
                    error = T(
                        "Please select a valid shipping option.",
                        "Veuillez sélectionner une option de livraison valide.")
                });
            }

            // ======================================
            // LOAD CART BEFORE PAYMENT VALIDATION
            // ======================================

            var cartBefore =
                await GetCartAsync(memberId.Value);

            if (cartBefore.Count == 0)
            {
                return BadRequest(new
                {
                    error = T(
                        "Your shopping cart is empty.",
                        "Votre panier est vide.")
                });
            }

            // ======================================
            // RECALCULATE SHIPPING AND TAX
            // NEVER TRUST CLIENT PRICES
            // ======================================

            var shippingResult =
                await GetShippingRates(
                    model,
                    cancellationToken);

            if (shippingResult is not JsonResult jsonResult ||
                jsonResult.Value == null)
            {
                return shippingResult;
            }

            var shippingData =
                JsonSerializer.SerializeToElement(
                    jsonResult.Value);

            if (!shippingData.TryGetProperty(
                    "taxCalculated",
                    out var taxCalculated) ||
                taxCalculated.ValueKind != JsonValueKind.True ||
                !shippingData.TryGetProperty(
                    "rates",
                    out var rates) ||
                rates.ValueKind != JsonValueKind.Array)
            {
                return BadRequest(new
                {
                    error = T(
                        "Shipping and tax must be calculated first.",
                        "La livraison et les taxes doivent être calculées.")
                });
            }

            decimal subtotal =
                shippingData.GetProperty(
                    "subtotal").GetDecimal();

            decimal shippingAmount = 0m;

            decimal taxAmount = 0m;

            decimal total = 0m;

            string taxCalculationId = "";

            string validatedRateId = "";

            int? estimatedDeliveryDays = null;

            bool rateFound = false;

            foreach (var rate in rates.EnumerateArray())
            {
                string provider =
                    rate.GetProperty("provider")
                        .GetString() ?? "";

                string service =
                    rate.GetProperty("service")
                        .GetString() ?? "";

                decimal rateTotal =
                    rate.GetProperty("total")
                        .GetDecimal();

                if (!string.Equals(
                        provider,
                        shippingProvider,
                        StringComparison.Ordinal) ||
                    !string.Equals(
                        service,
                        shippingService,
                        StringComparison.Ordinal) ||
                    rateTotal != expectedTotal)
                {
                    continue;
                }

                shippingAmount =
                    rate.GetProperty("amount")
                        .GetDecimal();

                taxAmount =
                    rate.GetProperty("taxAmount")
                        .GetDecimal();

                total = rateTotal;

                taxCalculationId =
                    rate.GetProperty("taxCalculationId")
                        .GetString() ?? "";

                validatedRateId =
                    rate.GetProperty("rateId")
                        .GetString() ?? "";

                if (rate.TryGetProperty("estimatedDays", out var daysValue) &&
                    int.TryParse(daysValue.ToString(), out int days) && days > 0)
                {
                    estimatedDeliveryDays = days;
                }

                rateFound = true;

                break;
            }

            if (!rateFound ||
                string.IsNullOrWhiteSpace(taxCalculationId) ||
                string.IsNullOrWhiteSpace(validatedRateId) ||
                shippingAmount < 0 ||
                taxAmount < 0 ||
                total != subtotal + shippingAmount + taxAmount)
            {
                return BadRequest(new
                {
                    error = T(
                        "The shipping price or tax has changed. Please recalculate your order.",
                        "Le tarif de livraison ou les taxes ont changé. Veuillez recalculer votre commande.")
                });
            }

            // ======================================
            // REVALIDATE DATABASE CART
            // ======================================

            var cart =
                await GetCartAsync(memberId.Value);

            var previousCart =
                cartBefore
                    .OrderBy(c => c.ProductId)
                    .Select(c => new
                    {
                        c.ProductId,
                        c.Price,
                        c.Quantity
                    })
                    .ToList();

            var currentCart =
                cart
                    .OrderBy(c => c.ProductId)
                    .Select(c => new
                    {
                        c.ProductId,
                        c.Price,
                        c.Quantity
                    })
                    .ToList();

            if (cart.Count == 0 ||
                !previousCart.SequenceEqual(currentCart) ||
                cart.Sum(c => c.Total) != subtotal)
            {
                return BadRequest(new
                {
                    error = T(
                        "Your cart has changed. Please recalculate your order.",
                        "Votre panier a changé. Veuillez recalculer votre commande.")
                });
            }

            long amountInCents =
                checked((long)Math.Round(
                    total * 100m,
                    0,
                    MidpointRounding.AwayFromZero));

            if (amountInCents < 50 ||
                amountInCents > 99999999)
            {
                return BadRequest(new
                {
                    error = T(
                        "Invalid payment amount.",
                        "Montant de paiement invalide.")
                });
            }

            // ======================================
            // CREATE PENDING ORDER
            // ======================================

            var order = new Order
            {
                MemberId = member.Id,

                FirstName = member.FirstName,
                LastName = member.LastName,
                Email = member.Email,

                Phone = model.Phone.Trim(),
                Address = model.Address.Trim(),
                City = model.City.Trim(),

                State = model.State.Trim()
                    .ToUpperInvariant(),

                ZipCode = model.ZipCode.Trim(),

                Subtotal = subtotal,
                ShippingAmount = shippingAmount,
                TaxAmount = taxAmount,
                Total = total,
                Country = "US",
                Currency = "USD",
                RequiresShipping = true,
                ShippingProvider = shippingProvider,
                ShippingService = shippingService,
                ShippingRateId = validatedRateId,
                EstimatedDeliveryDays = estimatedDeliveryDays,
                ShippingStatus = "Pending",
                StripeTaxCalculationId = taxCalculationId,
                IsLivePayment = _environment.IsProduction(),
                UpdatedAt = DateTime.UtcNow,

                OrderStatus = "Pending",
                PaymentStatus = "Pending",

                PaymentMethod = null,
                StripePaymentIntentId = null,
                PaidAt = null,

                CreatedAt = DateTime.UtcNow,

                OrderItems = cart.Select(item =>
                    new OrderItem
                    {
                        ProductId = item.ProductId,
                        ProductTitle = item.Title,
                        Price = item.Price,
                        Quantity = item.Quantity
                    }).ToList()
            };

            _context.Orders.Add(order);

            await _context.SaveChangesAsync(
                cancellationToken);

            // ======================================
            // CREATE STRIPE PAYMENT INTENT
            // ======================================

            try
            {
                var stripeClient =
                    new StripeClient(secretKey);

                var paymentIntentService =
                    new PaymentIntentService(stripeClient);

                var options =
                    new PaymentIntentCreateOptions
                    {
                        Amount = amountInCents,

                        Currency = "usd",

                        AutomaticPaymentMethods =
    new PaymentIntentAutomaticPaymentMethodsOptions
    {
        Enabled = true,
        AllowRedirects = "never"
    },

                        Description =
                            $"Sengele Ministries Shop - Order #{order.OrderId}",

                        Metadata =
                            new Dictionary<string, string>
                            {
                                {
                                    "PaymentType",
                                    "ShopOrder"
                                },
                                {
                                    "Organization",
                                    "Sengele Ministries"
                                },
                                {
                                    "OrderId",
                                    order.OrderId.ToString()
                                },
                                {
                                    "MemberId",
                                    member.Id.ToString()
                                },
                                {
                                    "ShippingProvider",
                                    shippingProvider
                                },
                                {
                                    "ShippingService",
                                    shippingService
                                },
                                {
                                    "ShippingRateId",
                                    validatedRateId
                                },
                                {
                                    "TaxCalculationId",
                                    taxCalculationId
                                }
                            }
                    };

                var requestOptions =
                    new RequestOptions
                    {
                        IdempotencyKey =
                            $"sengele-shop-order-{order.OrderId}"
                    };

                var paymentIntent =
                    await paymentIntentService.CreateAsync(
                        options,
                        requestOptions,
                        cancellationToken);

                order.StripePaymentIntentId =
                    paymentIntent.Id;
                order.UpdatedAt = DateTime.UtcNow;

                await _context.SaveChangesAsync(
                    cancellationToken);

                return Json(new
                {
                    success = true,

                    mode = _environment.IsProduction() ? "LIVE" : "TEST",

                    orderId = order.OrderId,

                    clientSecret =
                        paymentIntent.ClientSecret,

                    subtotal = order.Subtotal,

                    shippingAmount =
                        order.ShippingAmount,

                    taxAmount = order.TaxAmount,

                    total = order.Total,

                    currency = "USD",

                    confirmationUrl = Url.Action(
                        nameof(Confirmation),
                        "Checkout",
                        new
                        {
                            id = order.OrderId
                        })
                });
            }
            catch (StripeException)
            {
                return StatusCode(502, new
                {
                    error = T(
                        "Unable to initialize Stripe payment. Please try again.",
                        "Impossible d'initialiser le paiement Stripe. Veuillez réessayer.")
                });
            }
        }



        // ==========================================
        // ORDER CONFIRMATION
        // ==========================================

        [HttpGet]
        public async Task<IActionResult> Confirmation(int id)
        {
            var memberId = GetMemberId();

            if (memberId == null)
            {
                return RedirectToAction("Login", "Member");
            }

            var order = await _context.Orders
                .AsNoTracking()
                .Include(o => o.OrderItems)
                .FirstOrDefaultAsync(o =>
                    o.OrderId == id &&
                    o.MemberId == memberId.Value);

            if (order == null)
            {
                return NotFound();
            }

            return View(order);
        }

        // ==========================================
        // VALIDATE CUSTOMER FIELD
        // ==========================================

        private void ValidateField(
            string fieldName,
            string? value,
            int maxLength,
            string label)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                ModelState.AddModelError(
                    fieldName,
                    T(
                        $"{label} is required.",
                        $"{label} : champ obligatoire."));
            }
            else if (value.Length > maxLength)
            {
                ModelState.AddModelError(
                    fieldName,
                    T(
                        $"{label} is too long.",
                        $"{label} : valeur trop longue."));
            }
        }

        // ==========================================
        // GET CURRENT MEMBER ID
        // ==========================================

        private int? GetMemberId()
        {
            var claim =
                User.FindFirst("MemberId")
                ?? User.FindFirst(ClaimTypes.NameIdentifier);

            if (claim != null &&
                int.TryParse(claim.Value, out int memberId) &&
                memberId > 0)
            {
                return memberId;
            }

            return null;
        }

        // ==========================================
        // GET MEMBER CART FROM SQL SERVER
        // ==========================================

        private async Task<List<CartItem>> GetCartAsync(
            int memberId)
        {
            var databaseItems =
                await _context.ShoppingCartItems
                    .AsNoTracking()
                    .Where(c => c.MemberId == memberId)
                    .ToListAsync();

            if (databaseItems.Count == 0)
            {
                return new List<CartItem>();
            }

            var productIds = databaseItems
                .Select(c => c.ProductId)
                .Distinct()
                .ToList();

            var products = await _context.Products
                .AsNoTracking()
                .Where(p => productIds.Contains(p.ProductId))
                .ToListAsync();

            var cart = new List<CartItem>();

            foreach (var group in databaseItems
                .GroupBy(c => c.ProductId))
            {
                var product = products.FirstOrDefault(
                    p => p.ProductId == group.Key);

                if (product == null ||
                    !product.IsPublished ||
                    product.ProductType != "OwnProduct" ||
                    product.Currency != "USD" ||
                    product.Price <= 0 ||
                    decimal.Round(product.Price, 2) != product.Price ||
                    group.Any(c => c.Quantity <= 0))
                {
                    continue;
                }

                int quantity = group.Sum(c => c.Quantity);

                if (product.StockQuantity.HasValue &&
                    quantity > product.StockQuantity.Value)
                {
                    continue;
                }

                cart.Add(new CartItem
                {
                    ProductId = product.ProductId,
                    Title = product.Title,
                    Price = product.Price,
                    Quantity = quantity,
                    ImageUrl = product.ImageUrl
                });
            }

            return cart;
        }
    }
}

