using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using Stripe;

namespace SengeleMinistries.Controllers
{
    [Authorize(Policy = "AdminOnly")]
    [Route("StripeReconciliation")]
    public class StripeReconciliationController : Controller
    {
        private readonly ApplicationDbContext _context;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public StripeReconciliationController(
            ApplicationDbContext context,
            IConfiguration configuration,
            IWebHostEnvironment environment)
        {
            _context = context;
            _configuration = configuration;
            _environment = environment;
        }

        [HttpGet]
        public IActionResult Index()
        {
            if (!_environment.IsDevelopment())
                return NotFound();

            var tokens = HttpContext.RequestServices
                .GetRequiredService<
                    Microsoft.AspNetCore.Antiforgery.IAntiforgery>()
                .GetAndStoreTokens(HttpContext);

            var token = System.Net.WebUtility.HtmlEncode(
                tokens.RequestToken);

            return Content(
                $"""
                <html>
                <body>
                    <h2>Stripe Sandbox Reconciliation</h2>
                    <form method="post"
                          action="/StripeReconciliation/12">
                        <input type="hidden"
                               name="__RequestVerificationToken"
                               value="{token}" />
                        <button type="submit">
                            Verify and synchronize Order #12
                        </button>
                    </form>
                </body>
                </html>
                """,
                "text/html");
        }

        [HttpPost("{id:int}")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reconcile(int id)
        {
            if (!_environment.IsDevelopment())
                return NotFound();

            var secretKey =
                _configuration["StripeShop:SecretKey"];

            if (string.IsNullOrWhiteSpace(secretKey) ||
                !secretKey.StartsWith("sk_test_"))
            {
                return BadRequest(
                    "A Stripe test secret key is required.");
            }

            var order = await _context.Orders
                .AsNoTracking()
                .FirstOrDefaultAsync(o => o.OrderId == id);

            if (order == null)
                return NotFound("Order not found.");

            if (string.IsNullOrWhiteSpace(
                order.StripePaymentIntentId))
            {
                return BadRequest(
                    "PaymentIntent ID is missing.");
            }

            try
            {
                var stripeClient =
                    new StripeClient(secretKey);

                var service =
                    new PaymentIntentService(stripeClient);

                var payment = await service.GetAsync(
                    order.StripePaymentIntentId);

                if (payment.Livemode ||
                    payment.Id != order.StripePaymentIntentId ||
                    payment.Status != "succeeded" ||
                    payment.Currency != "usd")
                {
                    return BadRequest(
                        "Stripe payment validation failed.");
                }

                if (order.Total <= 0 ||
                    order.Total != decimal.Round(order.Total, 2))
                {
                    return BadRequest("Invalid order total.");
                }

                long expectedAmount =
                    checked((long)(order.Total * 100m));

                if (payment.Amount != expectedAmount ||
                    payment.AmountReceived != expectedAmount)
                {
                    return BadRequest(
                        "Payment amount does not match.");
                }

                if (payment.Metadata == null ||
                    !payment.Metadata.TryGetValue(
                        "Organization", out var organization) ||
                    organization != "Sengele Ministries" ||
                    !payment.Metadata.TryGetValue(
                        "PaymentType", out var paymentType) ||
                    paymentType != "ShopOrder" ||
                    !payment.Metadata.TryGetValue(
                        "OrderId", out var orderId) ||
                    orderId != order.OrderId.ToString() ||
                    !payment.Metadata.TryGetValue(
                        "MemberId", out var memberId) ||
                    memberId != order.MemberId.ToString())
                {
                    return BadRequest(
                        "Payment metadata does not match.");
                }

                if (order.PaymentStatus == "Paid")
                {
                    return Ok(new
                    {
                        success = true,
                        message = "Order is already paid.",
                        orderId = order.OrderId
                    });
                }

                var paidAt = DateTime.UtcNow;

                int updatedRows = await _context.Orders
                    .Where(o =>
                        o.OrderId == id &&
                        o.MemberId == order.MemberId &&
                        o.Total == order.Total &&
                        o.StripePaymentIntentId == payment.Id &&
                        o.PaymentStatus == "Pending" &&
                        o.OrderStatus == "Pending")
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(
                            o => o.PaymentStatus, "Paid")
                        .SetProperty(
                            o => o.PaymentMethod, "Stripe")
                        .SetProperty(
                            o => o.OrderStatus, "Processing")
                        .SetProperty(
                            o => o.PaidAt, (DateTime?)paidAt));

                if (updatedRows == 0)
                {
                    return Conflict(
                        "Order status changed. Refresh and verify.");
                }

                return Ok(new
                {
                    success = true,
                    orderId = order.OrderId,
                    amount = order.Total,
                    currency = "USD",
                    paymentStatus = "Paid",
                    orderStatus = "Processing",
                    message = "Stripe payment synchronized successfully."
                });
            }
            catch (StripeException)
            {
                return StatusCode(
                    502,
                    "Unable to verify payment with Stripe.");
            }
        }
    }
}