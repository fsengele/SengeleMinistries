using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace SengeleMinistries.Services
{
    public class AwinSynchronizationService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<AwinSynchronizationService> _logger;

        public AwinSynchronizationService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<AwinSynchronizationService> logger)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            // ==========================================
            // AUTOMATIC SYNCHRONIZATION SETTINGS
            // ==========================================

            var enabled = _configuration.GetValue<bool>(
                "Awin:AutoSyncEnabled",
                false);

            if (!enabled)
            {
                _logger.LogInformation(
                    "[AWIN SYNC] Automatic synchronization is disabled.");

                return;
            }

            var feedUrl = _configuration["Awin:FeedUrl"];

            if (string.IsNullOrWhiteSpace(feedUrl))
            {
                _logger.LogWarning(
                    "[AWIN SYNC] Feed URL is not configured.");

                return;
            }

            // ==========================================
            // SYNCHRONIZATION INTERVAL
            // ==========================================

            var intervalHours = Math.Clamp(
                _configuration.GetValue<int>(
                    "Awin:SyncIntervalHours",
                    24),
                1,
                168);

            var syncInterval =
                TimeSpan.FromHours(intervalHours);

            var retryInterval =
                TimeSpan.FromMinutes(30);

            _logger.LogInformation(
                "[AWIN SYNC] Automatic synchronization enabled. Interval: {Hours} hours.",
                intervalHours);

            try
            {
                // Allow the website to finish starting.

                await Task.Delay(
                    TimeSpan.FromMinutes(2),
                    stoppingToken);

                while (!stoppingToken.IsCancellationRequested)
                {
                    var nextDelay = syncInterval;

                    try
                    {
                        _logger.LogInformation(
                            "[AWIN SYNC] Starting automatic catalog synchronization.");

                        using var scope =
                            _scopeFactory.CreateScope();

                        var awinService =
                            scope.ServiceProvider
                                .GetRequiredService<AwinProductService>();

                        var processedCount =
                            await awinService.ImportFullCatalogAsync(
                                stoppingToken);

                        if (processedCount == 0)
                        {
                            _logger.LogWarning(
                                "[AWIN SYNC] No eligible products were processed.");

                            nextDelay = retryInterval;
                        }
                        else
                        {
                            _logger.LogInformation(
                                "[AWIN SYNC] Synchronization completed. Products processed: {Count}",
                                processedCount);
                        }
                    }
                    catch (OperationCanceledException)
                        when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // Protect private feed URLs and secrets.

                        _logger.LogError(
                            "[AWIN SYNC] Synchronization failed. Error type: {ErrorType}",
                            ex.GetType().Name);

                        nextDelay = retryInterval;
                    }

                    _logger.LogInformation(
                        "[AWIN SYNC] Next synchronization in {Minutes} minutes.",
                        nextDelay.TotalMinutes);

                    await Task.Delay(
                        nextDelay,
                        stoppingToken);
                }
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                // Normal application shutdown.
            }
            finally
            {
                _logger.LogInformation(
                    "[AWIN SYNC] Synchronization service stopped.");
            }
        }
    }
}