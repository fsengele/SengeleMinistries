using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Services;
using Stripe;
using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace SengeleMinistries.Controllers
{
    [ApiController]
    [AllowAnonymous]
    [Route("StripeWebhook")]
    public class StripeWebhookController : ControllerBase
    {
        private readonly IConfiguration _configuration;
        private readonly ILogger<StripeWebhookController> _logger;
        private readonly ApplicationDbContext _context;
        private readonly IWebHostEnvironment _environment;
        private readonly IEmailSender _emailSender;

        public StripeWebhookController(
            IConfiguration configuration,
            ILogger<StripeWebhookController> logger,
            ApplicationDbContext context,
            IWebHostEnvironment environment,
            IEmailSender emailSender)
        {
            _configuration = configuration;
            _logger = logger;
            _context = context;
            _environment = environment;
            _emailSender = emailSender;
        }

        // ==========================================
        // RECEIVE STRIPE WEBHOOK
        // ==========================================

        [HttpPost]
        public async Task<IActionResult> Index()
        {
            var webhookSecrets = new[]
            {
                _configuration["StripeShop:WebhookSecret"],
                _configuration["Stripe:WebhookSecret"]
            }
            .Where(secret => !string.IsNullOrWhiteSpace(secret))
            .Select(secret => secret!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

            if (webhookSecrets.Length == 0)
            {
                _logger.LogError(
                    "Stripe webhook secrets are not configured.");

                return StatusCode(503);
            }

            string json;

            using (var reader = new StreamReader(Request.Body))
            {
                json = await reader.ReadToEndAsync();
            }

            var signature =
                Request.Headers["Stripe-Signature"].ToString();

            if (string.IsNullOrWhiteSpace(signature))
            {
                return BadRequest();
            }

            Event? stripeEvent = null;

            // ==========================================
            // VERIFY STRIPE SIGNATURE
            // ==========================================

            foreach (var webhookSecret in webhookSecrets)
            {
                try
                {
                    stripeEvent = EventUtility.ConstructEvent(
                        json,
                        signature,
                        webhookSecret);

                    break;
                }
                catch (StripeException)
                {
                    // Try the other configured secret.
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Invalid Stripe webhook payload.");

                    return BadRequest();
                }
            }

            if (stripeEvent == null)
            {
                return BadRequest();
            }

            bool isProduction = _environment.IsProduction();

            if (stripeEvent.Livemode != isProduction)
            {
                _logger.LogWarning(
                    "Stripe event environment mismatch.");

                return BadRequest();
            }

            if (stripeEvent.Type != "payment_intent.succeeded")
            {
                return Ok();
            }

            if (stripeEvent.Data.Object is not PaymentIntent payment)
            {
                return BadRequest();
            }

            if (payment.Status != "succeeded" ||
                payment.AmountReceived != payment.Amount ||
                payment.Currency != "usd" ||
                payment.AmountReceived <= 0)
            {
                return BadRequest();
            }

            // ==========================================
            // VERIFY PAYMENT METADATA
            // ==========================================

            if (payment.Metadata == null ||
                !payment.Metadata.TryGetValue(
                    "Organization", out var organization) ||
                organization != "Sengele Ministries" ||
                !payment.Metadata.TryGetValue(
                    "PaymentType", out var paymentType))
            {
                return Ok();
            }

            // ==========================================
            // DONATIONS
            // ==========================================

            if (paymentType == "Donation")
            {
                _logger.LogInformation(
                    "Stripe donation confirmed: {PaymentId}",
                    payment.Id);

                return Ok();
            }

            if (paymentType != "ShopOrder")
            {
                return Ok();
            }

            // ==========================================
            // VALIDATE ORDER AND MEMBER
            // ==========================================

            if (!payment.Metadata.TryGetValue(
                    "OrderId", out var orderIdText) ||
                !int.TryParse(orderIdText, out int orderId) ||
                orderId <= 0 ||
                !payment.Metadata.TryGetValue(
                    "MemberId", out var memberIdText) ||
                !int.TryParse(memberIdText, out int memberId))
            {
                return BadRequest();
            }

            var order = await _context.Orders
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.OrderId == orderId);

            if (order == null)
            {
                return StatusCode(503);
            }

            if (order.StripePaymentIntentId != payment.Id ||
                order.MemberId != memberId ||
                order.Total <= 0 ||
                decimal.Round(order.Total, 2) != order.Total ||
                order.Currency != "USD")
            {
                _logger.LogError(
                    "Payment validation failed for order {OrderId}.",
                    orderId);

                return StatusCode(503);
            }

            long expectedAmount =
                checked((long)(order.Total * 100m));

            if (payment.Amount != expectedAmount ||
                payment.AmountReceived != expectedAmount)
            {
                return StatusCode(503);
            }

            if (order.IsLivePayment.HasValue &&
                order.IsLivePayment.Value != stripeEvent.Livemode)
            {
                return BadRequest();
            }

            // Protect previously paid legacy orders from
            // accidental stock deductions.

            if (string.IsNullOrWhiteSpace(
                    order.StripeTaxCalculationId) &&
                order.PaymentStatus == "Paid")
            {
                return Ok();
            }

            if (order.FinalizedAt.HasValue &&
                order.PaymentStatus == "Paid")
            {
                return Ok();
            }

            try
            {
                // ==========================================
                // STEP 1: PAYMENT AND INVENTORY
                // ==========================================

                await FinalizeInventoryAsync(
                    orderId,
                    payment.Id,
                    stripeEvent.Livemode);

                // ==========================================
                // STEP 2: RECORD STRIPE TAX
                // ==========================================

                await RecordTaxAsync(orderId);

                // ==========================================
                // STEP 3: SEND CUSTOMER RECEIPT
                // ==========================================

                await SendReceiptAsync(orderId);

                // ==========================================
                // STEP 4: COMPLETE FINALIZATION
                // ==========================================

                await _context.Orders
                    .Where(o =>
                        o.OrderId == orderId &&
                        o.PaymentStatus == "Paid" &&
                        o.StockUpdatedAt != null &&
                        o.CartClearedAt != null &&
                        o.TaxRecordedAt != null &&
                        o.ConfirmationEmailSentAt != null &&
                        o.FinalizedAt == null)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            o => o.FinalizedAt,
                            (DateTime?)DateTime.UtcNow)
                        .SetProperty(
                            o => o.UpdatedAt,
                            (DateTime?)DateTime.UtcNow));

                _logger.LogInformation(
                    "Stripe payment processed for order {OrderId}.",
                    orderId);

                return Ok();
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Order finalization failed for order {OrderId}.",
                    orderId);

                // Stripe can retry the webhook.
                return StatusCode(503);
            }
        }

        // ==========================================
        // FINALIZE PAYMENT AND INVENTORY
        // ==========================================

        private async Task FinalizeInventoryAsync(
            int orderId,
            string paymentIntentId,
            bool isLivePayment)
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            // Acquire an exclusive order-row lock.

            int lockedRows = await _context.Orders
                .Where(o =>
                    o.OrderId == orderId &&
                    o.StripePaymentIntentId == paymentIntentId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        o => o.UpdatedAt,
                        (DateTime?)DateTime.UtcNow));

            if (lockedRows != 1)
            {
                throw new InvalidOperationException(
                    "Unable to lock the order.");
            }

            var order = await _context.Orders
                .AsNoTracking()
                .Include(o => o.OrderItems)
                .SingleAsync(o => o.OrderId == orderId);

            if (order.PaymentStatus != "Pending" &&
                order.PaymentStatus != "Paid")
            {
                throw new InvalidOperationException(
                    "Unexpected payment status.");
            }

            var now = DateTime.UtcNow;

            if (order.PaymentStatus == "Pending")
            {
                await _context.Orders
                    .Where(o => o.OrderId == orderId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            o => o.PaymentStatus, "Paid")
                        .SetProperty(
                            o => o.PaymentMethod, "Stripe")
                        .SetProperty(
                            o => o.PaidAt, (DateTime?)now)
                        .SetProperty(
                            o => o.IsLivePayment,
                            (bool?)isLivePayment)
                        .SetProperty(
                            o => o.OrderStatus, "Processing"));
            }

            // Do not automatically process old orders
            // without the new checkout information.

            if (string.IsNullOrWhiteSpace(
                    order.StripeTaxCalculationId))
            {
                await _context.Orders
                    .Where(o => o.OrderId == orderId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            o => o.OrderStatus,
                            "FulfillmentReview"));

                await transaction.CommitAsync();
                return;
            }

            if (!order.StockUpdatedAt.HasValue)
            {
                var purchasedItems = order.OrderItems
                    .GroupBy(i => i.ProductId)
                    .Select(g => new
                    {
                        ProductId = g.Key,
                        Quantity = g.Sum(i => i.Quantity)
                    })
                    .OrderBy(i => i.ProductId)
                    .ToList();

                bool stockAvailable =
                    purchasedItems.Count > 0;

                foreach (var item in purchasedItems)
                {
                    var product = await _context.Products
                        .AsNoTracking()
                        .FirstOrDefaultAsync(p =>
                            p.ProductId == item.ProductId);

                    if (product == null ||
                        product.ProductType != "OwnProduct" ||
                        item.Quantity <= 0 ||
                        (product.StockQuantity.HasValue &&
                         product.StockQuantity.Value < item.Quantity))
                    {
                        stockAvailable = false;
                        break;
                    }
                }

                if (!stockAvailable)
                {
                    await _context.Orders
                        .Where(o => o.OrderId == orderId)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(
                                o => o.OrderStatus,
                                "FulfillmentReview"));

                    await transaction.CommitAsync();

                    _logger.LogWarning(
                        "Paid order {OrderId} requires stock review.",
                        orderId);

                    return;
                }

                foreach (var item in purchasedItems)
                {
                    await _context.Products
                        .Where(p =>
                            p.ProductId == item.ProductId &&
                            p.StockQuantity != null)
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(
                                p => p.StockQuantity,
                                p => p.StockQuantity - item.Quantity));
                }

                await _context.Orders
                    .Where(o => o.OrderId == orderId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            o => o.StockUpdatedAt,
                            (DateTime?)now));
            }

            // ==========================================
            // REMOVE PURCHASED CART QUANTITIES
            // ==========================================

            if (!order.CartClearedAt.HasValue)
            {
                foreach (var group in order.OrderItems
                    .GroupBy(i => i.ProductId))
                {
                    int remaining = group.Sum(i => i.Quantity);

                    var cartItems = await _context.ShoppingCartItems
                        .AsNoTracking()
                        .Where(c =>
                            c.MemberId == order.MemberId &&
                            c.ProductId == group.Key &&
                            c.CreatedAt <= order.CreatedAt &&
                            (c.UpdatedAt == null ||
                             c.UpdatedAt <= order.CreatedAt))
                        .OrderBy(c => c.ShoppingCartItemId)
                        .ToListAsync();

                    foreach (var cartItem in cartItems)
                    {
                        if (remaining <= 0)
                        {
                            break;
                        }

                        int quantityToRemove = Math.Min(
                            remaining,
                            cartItem.Quantity);

                        if (quantityToRemove <= 0)
                        {
                            continue;
                        }

                        if (quantityToRemove == cartItem.Quantity)
                        {
                            await _context.ShoppingCartItems
                                .Where(c =>
                                    c.ShoppingCartItemId ==
                                    cartItem.ShoppingCartItemId)
                                .ExecuteDeleteAsync();
                        }
                        else
                        {
                            await _context.ShoppingCartItems
                                .Where(c =>
                                    c.ShoppingCartItemId ==
                                    cartItem.ShoppingCartItemId)
                                .ExecuteUpdateAsync(setters => setters
                                    .SetProperty(
                                        c => c.Quantity,
                                        c => c.Quantity -
                                             quantityToRemove)
                                    .SetProperty(
                                        c => c.UpdatedAt,
                                        (DateTime?)now));
                        }

                        remaining -= quantityToRemove;
                    }
                }

                await _context.Orders
                    .Where(o => o.OrderId == orderId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            o => o.CartClearedAt,
                            (DateTime?)now));
            }

            await transaction.CommitAsync();
        }

        // ==========================================
        // RECORD STRIPE TAX TRANSACTION
        // ==========================================

        private async Task RecordTaxAsync(int orderId)
        {
            var order = await _context.Orders
                .AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);

            if (order.PaymentStatus != "Paid" ||
                order.TaxRecordedAt.HasValue)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(
                    order.StripeTaxCalculationId))
            {
                throw new InvalidOperationException(
                    "Stripe tax calculation is missing.");
            }

            var secretKey =
                _configuration["StripeShop:SecretKey"]?.Trim();

            var expectedPrefix = _environment.IsProduction()
                ? "sk_live_"
                : "sk_test_";

            if (string.IsNullOrWhiteSpace(secretKey) ||
                !secretKey.StartsWith(
                    expectedPrefix,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Stripe Shop configuration is invalid.");
            }

            var stripeClient = new StripeClient(secretKey);

            var service =
                new Stripe.Tax.TransactionService(stripeClient);

            var options =
                new Stripe.Tax.TransactionCreateFromCalculationOptions
                {
                    Calculation = order.StripeTaxCalculationId,

                    Reference =
                        $"sengele-order-{order.OrderId}"
                };

            var requestOptions = new RequestOptions
            {
                IdempotencyKey =
                    $"sengele-tax-{order.StripePaymentIntentId}"
            };

            var taxTransaction =
                await service.CreateFromCalculationAsync(
                    options,
                    requestOptions);

            await _context.Orders
                .Where(o =>
                    o.OrderId == orderId &&
                    o.TaxRecordedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        o => o.StripeTaxTransactionId,
                        taxTransaction.Id)
                    .SetProperty(
                        o => o.TaxRecordedAt,
                        (DateTime?)DateTime.UtcNow)
                    .SetProperty(
                        o => o.UpdatedAt,
                        (DateTime?)DateTime.UtcNow));
        }

        // ==========================================
        // SEND PAYMENT RECEIPT
        // ==========================================

        private async Task SendReceiptAsync(int orderId)
        {
            await using var transaction =
                await _context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable);

            int lockedRows = await _context.Orders
                .Where(o =>
                    o.OrderId == orderId &&
                    o.PaymentStatus == "Paid" &&
                    o.ConfirmationEmailSentAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        o => o.UpdatedAt,
                        (DateTime?)DateTime.UtcNow));

            if (lockedRows == 0)
            {
                await transaction.CommitAsync();
                return;
            }

            var order = await _context.Orders
                .AsNoTracking()
                .Include(o => o.OrderItems)
                .SingleAsync(o => o.OrderId == orderId);

            var body = new StringBuilder();

            body.Append(
                "<div style='font-family:Arial,sans-serif;" +
                "max-width:650px;margin:auto;color:#222;'>");

            body.Append(
                "<h1 style='color:#174d32;'>Sengele Ministries</h1>");

            body.Append("<h2>Payment Confirmation</h2>");

            body.Append(
                $"<p>Dear {WebUtility.HtmlEncode(order.FirstName)},</p>");

            body.Append(
                "<p>Thank you for your purchase. " +
                "Your payment has been received successfully.</p>");

            body.Append(
                $"<p><strong>Order:</strong> #{order.OrderId}</p>");

            body.Append(
                "<p><strong>Payment status:</strong> Paid</p>");

            body.Append("<h3>Order Items</h3><ul>");

            foreach (var item in order.OrderItems)
            {
                body.Append(
                    $"<li>{WebUtility.HtmlEncode(item.ProductTitle)}" +
                    $" × {item.Quantity} — " +
                    $"${item.Price * item.Quantity:0.00}</li>");
            }

            body.Append("</ul><hr>");

            body.Append(
                $"<p>Subtotal: ${order.Subtotal:0.00}</p>");

            body.Append(
                $"<p>Shipping: ${order.ShippingAmount:0.00}</p>");

            body.Append(
                $"<p>Sales tax: ${order.TaxAmount:0.00}</p>");

            body.Append(
                $"<h3>Total paid: ${order.Total:0.00} USD</h3>");

            body.Append("<h3>Shipping Information</h3>");

            body.Append(
                $"<p>{WebUtility.HtmlEncode(order.Address)}");

            body.Append(
                $"<br>{WebUtility.HtmlEncode(order.City)}, " +
                $"{WebUtility.HtmlEncode(order.State)} " +
                $"{WebUtility.HtmlEncode(order.ZipCode)}</p>");

            body.Append(
                $"<p>Carrier: " +
                $"{WebUtility.HtmlEncode(order.ShippingProvider)}</p>");

            body.Append(
                $"<p>Service: " +
                $"{WebUtility.HtmlEncode(order.ShippingService)}</p>");

            if (order.OrderStatus == "FulfillmentReview")
            {
                body.Append(
                    "<p>Your payment is confirmed. " +
                    "Your order requires additional review " +
                    "before shipment.</p>");
            }
            else
            {
                body.Append(
                    "<p>Your order is being prepared for shipment.</p>");
            }

            body.Append(
                "<p>Thank you for supporting Sengele Ministries.</p>");

            body.Append(
                "<p><a href='https://www.sengeleministries.com'>" +
                "www.sengeleministries.com</a></p>");

            body.Append("</div>");

            string subject =
                $"Sengele Ministries - Payment Receipt #{order.OrderId}";

            if (order.IsLivePayment != true)
            {
                subject = "[TEST] " + subject;
            }

            await _emailSender.SendEmailAsync(
                order.Email,
                subject,
                body.ToString());

            await _context.Orders
                .Where(o => o.OrderId == orderId)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(
                        o => o.ConfirmationEmailSentAt,
                        (DateTime?)DateTime.UtcNow)
                    .SetProperty(
                        o => o.UpdatedAt,
                        (DateTime?)DateTime.UtcNow));

            await transaction.CommitAsync();
        }
    }
}