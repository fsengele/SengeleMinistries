using System.Net;
using System.Net.Http.Json;

namespace SengeleMinistries.Services
{
    public class IndexNowService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<IndexNowService> _logger;
        private readonly IWebHostEnvironment _environment;

        private const string Host =
            "www.sengeleministries.com";

        private const string BaseUrl =
            "https://www.sengeleministries.com";

        private const string ApiKey =
            "340b244a8cff4e2aa8d6f46ef6cf880f";

        private const string Endpoint =
            "https://api.indexnow.org/indexnow";

        public IndexNowService(
            HttpClient httpClient,
            ILogger<IndexNowService> logger,
            IWebHostEnvironment environment)
        {
            _httpClient = httpClient;
            _logger = logger;
            _environment = environment;
        }

        public Task<bool> SubmitUrlAsync(
            string url,
            CancellationToken cancellationToken = default)
        {
            return SubmitUrlsAsync(
                new[] { url },
                cancellationToken);
        }

        public async Task<bool> SubmitUrlsAsync(
            IEnumerable<string> urls,
            CancellationToken cancellationToken = default)
        {
            // Prevent submissions during local development.
            if (!_environment.IsProduction())
            {
                return false;
            }

            var validUrls = urls
                .Where(IsValidUrl)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (validUrls.Count == 0)
            {
                return false;
            }

            bool allSucceeded = true;

            foreach (var batch in validUrls.Chunk(10000))
            {
                var payload = new
                {
                    host = Host,
                    key = ApiKey,
                    keyLocation =
                        $"{BaseUrl}/{ApiKey}.txt",
                    urlList = batch
                };

                try
                {
                    using var response =
                        await _httpClient.PostAsJsonAsync(
                            Endpoint,
                            payload,
                            cancellationToken);

                    if (response.StatusCode == HttpStatusCode.OK ||
                        response.StatusCode == HttpStatusCode.Accepted)
                    {
                        _logger.LogInformation(
                            "IndexNow accepted {Count} URLs. Status: {Status}",
                            batch.Length,
                            (int)response.StatusCode);
                    }
                    else
                    {
                        allSucceeded = false;

                        _logger.LogWarning(
                            "IndexNow submission failed. Status: {Status}",
                            (int)response.StatusCode);
                    }
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    allSucceeded = false;

                    _logger.LogWarning(
                        "IndexNow submission error: {ErrorType}",
                        ex.GetType().Name);
                }
            }

            return allSucceeded;
        }

        private static bool IsValidUrl(string url)
        {
            if (!Uri.TryCreate(
                url,
                UriKind.Absolute,
                out var uri))
            {
                return false;
            }

            return uri.Scheme == Uri.UriSchemeHttps
                && uri.Host.Equals(
                    Host,
                    StringComparison.OrdinalIgnoreCase)
                && uri.IsDefaultPort
                && string.IsNullOrEmpty(uri.UserInfo)
                && string.IsNullOrEmpty(uri.Fragment);
        }
    }
}