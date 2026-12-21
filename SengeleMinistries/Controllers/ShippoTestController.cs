using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SengeleMinistries.Services;
using System.Text.Json;

namespace SengeleMinistries.Controllers
{
    [Authorize(Policy = "AdminOnly")]
    [Route("ShippoTest")]
    public class ShippoTestController : Controller
    {
        private readonly ShippoService _shippoService;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public ShippoTestController(
            ShippoService shippoService,
            IConfiguration configuration,
            IWebHostEnvironment environment)
        {
            _shippoService = shippoService;
            _configuration = configuration;
            _environment = environment;
        }

        [HttpGet]
        public async Task<IActionResult> Index(
            CancellationToken cancellationToken)
        {
            // LOCAL DEVELOPMENT ONLY
            if (!_environment.IsDevelopment())
            {
                return NotFound();
            }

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
                    return BadRequest(new
                    {
                        error = $"Missing Shippo:Sender:{field}"
                    });
                }
            }

            // SENGELE MINISTRIES SHIPPING ADDRESS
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

            // PUBLIC ADDRESS FOR TESTING ONLY
            var recipientAddress = new
            {
                name = "Shipping Test",
                street1 = "1000 4th Ave",
                city = "Seattle",
                state = "WA",
                zip = "98104",
                country = "US"
            };

            // TEST PACKAGE
            var parcels = new object[]
            {
                new
                {
                    length = "12",
                    width = "8",
                    height = "4",
                    distance_unit = "in",
                    weight = "32",
                    mass_unit = "oz"
                }
            };

            try
            {
                var result =
                    await _shippoService.GetShippingRatesAsync(
                        senderAddress,
                        recipientAddress,
                        parcels,
                        cancellationToken);

                var shippingRates =
                    new List<object>();

                if (result.TryGetProperty(
                    "rates",
                    out var rates) &&
                    rates.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rate in rates.EnumerateArray())
                    {
                        shippingRates.Add(new
                        {
                            provider = ReadValue(
                                rate, "provider"),

                            service = rate.TryGetProperty(
                                "servicelevel",
                                out var serviceLevel)
                                ? ReadValue(serviceLevel, "name")
                                : "",

                            amount = ReadValue(
                                rate, "amount"),

                            currency = ReadValue(
                                rate, "currency"),

                            estimatedDays = ReadValue(
                                rate, "estimated_days")
                        });
                    }
                }

                return Json(new
                {
                    success = shippingRates.Count > 0,
                    mode = "TEST",
                    shipmentStatus = ReadValue(
                        result, "status"),
                    rateCount = shippingRates.Count,
                    rates = shippingRates
                });
            }
            catch (InvalidOperationException)
            {
                return BadRequest(new
                {
                    error = "Check your Shippo test configuration."
                });
            }
            catch (HttpRequestException)
            {
                return StatusCode(502, new
                {
                    error = "Shippo API request failed."
                });
            }
            catch (JsonException)
            {
                return StatusCode(502, new
                {
                    error = "Invalid response from Shippo."
                });
            }
        }

        private static string ReadValue(
            JsonElement element,
            string property)
        {
            if (element.ValueKind == JsonValueKind.Object &&
                element.TryGetProperty(property, out var value))
            {
                return value.ToString();
            }

            return string.Empty;
        }
    }
}
