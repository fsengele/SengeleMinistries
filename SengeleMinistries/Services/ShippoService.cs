using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System.Net.Http.Json;
using System.Text.Json;

namespace SengeleMinistries.Services
{
    public class ShippoService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;
        private readonly IWebHostEnvironment _environment;

        public ShippoService(
            HttpClient httpClient,
            IConfiguration configuration,
            IWebHostEnvironment environment)
        {
            _httpClient = httpClient;
            _configuration = configuration;
            _environment = environment;
        }

        // ==========================================
        // GET SHIPPING RATES
        // ==========================================

        public async Task<JsonElement> GetShippingRatesAsync(
            object senderAddress,
            object recipientAddress,
            object[] parcels,
            CancellationToken cancellationToken = default)
        {
            var apiKey =
                _configuration["Shippo:ApiKey"]?.Trim();

            if (string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException(
                    "Shippo API key is not configured.");
            }

            // ==========================================
            // VALIDATE SHIPPO ENVIRONMENT
            // ==========================================

            if (_environment.IsProduction())
            {
                if (!apiKey.StartsWith(
                    "shippo_live_",
                    StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Shippo live key is required in production.");
                }
            }
            else
            {
                if (!apiKey.StartsWith(
                    "shippo_test_",
                    StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "Shippo test key is required outside production.");
                }
            }

            // ==========================================
            // VALIDATE SHIPMENT INFORMATION
            // ==========================================

            ArgumentNullException.ThrowIfNull(senderAddress);

            ArgumentNullException.ThrowIfNull(recipientAddress);

            if (parcels == null || parcels.Length == 0)
            {
                throw new ArgumentException(
                    "At least one parcel is required.",
                    nameof(parcels));
            }

            // ==========================================
            // PREPARE SHIPMENT
            // ==========================================

            var shipment = new
            {
                address_from = senderAddress,

                address_to = recipientAddress,

                parcels = parcels,

                async = false
            };

            // ==========================================
            // CREATE SHIPPO API REQUEST
            // ==========================================

            using var request = new HttpRequestMessage(
                HttpMethod.Post,
                "https://api.goshippo.com/shipments/");

            request.Headers.TryAddWithoutValidation(
                "Authorization",
                $"ShippoToken {apiKey}");

            request.Content = JsonContent.Create(shipment);

            // ==========================================
            // SEND REQUEST
            // ==========================================

            using var response = await _httpClient.SendAsync(
                request,
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"Shippo request failed: {(int)response.StatusCode}");
            }

            // ==========================================
            // READ SHIPPING RATES
            // ==========================================

            var json = await response.Content.ReadAsStringAsync(
                cancellationToken);

            using var document = JsonDocument.Parse(json);

            return document.RootElement.Clone();
        }
    }
}