using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;

namespace SengeleMinistries.Services
{
    public class WeeklyBlessingBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<WeeklyBlessingBackgroundService> _logger;

        public WeeklyBlessingBackgroundService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<WeeklyBlessingBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _logger = logger;
        }

        // ==========================================
        // AUTOMATIC WEEKLY BLESSING SCHEDULE
        // ==========================================

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            _logger.LogInformation(
                "Weekly blessing background service started.");

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(30),
                    stoppingToken);

                TimeZoneInfo? seattleTimeZone =
                    GetSeattleTimeZone();

                if (seattleTimeZone == null)
                {
                    _logger.LogError(
                        "Seattle time zone is unavailable.");

                    return;
                }

                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        bool enabled =
                            _configuration.GetValue<bool>(
                                "WeeklyBlessing:Enabled");

                        if (enabled)
                        {
                            DateTimeOffset seattleNow =
                                TimeZoneInfo.ConvertTime(
                                    DateTimeOffset.UtcNow,
                                    seattleTimeZone);

                            int sendHour = Math.Clamp(
                                _configuration.GetValue<int>(
                                    "WeeklyBlessing:SendHour", 7),
                                0,
                                23);

                            // Sunday at 7 AM Seattle time.
                            // Catch up later on Sunday if necessary.

                            if (seattleNow.DayOfWeek ==
                                    DayOfWeek.Sunday &&
                                seattleNow.Hour >= sendHour)
                            {
                                await ProcessWeeklyBlessingAsync(
                                    seattleNow.Date,
                                    stoppingToken);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                        when (stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(
                            "Weekly blessing cycle failed. Error type: {ErrorType}",
                            ex.GetType().Name);
                    }

                    await Task.Delay(
                        TimeSpan.FromMinutes(5),
                        stoppingToken);
                }
            }
            catch (OperationCanceledException)
                when (stoppingToken.IsCancellationRequested)
            {
                // Normal application shutdown.
            }

            _logger.LogInformation(
                "Weekly blessing background service stopped.");
        }

        // ==========================================
        // WEEKLY DELIVERY WITH SQL SERVER LOCK
        // ==========================================

        private async Task ProcessWeeklyBlessingAsync(
            DateTime weekStart,
            CancellationToken cancellationToken)
        {
            await using var scope =
                _scopeFactory.CreateAsyncScope();

            var db = scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>();

            var blessingService = scope.ServiceProvider
                .GetRequiredService<WeeklyBlessingService>();

            await db.Database.OpenConnectionAsync(
                cancellationToken);

            try
            {
                await using var command =
                    db.Database.GetDbConnection()
                        .CreateCommand();

                command.CommandText = """
                    DECLARE @result int;

                    EXEC @result = sp_getapplock
                        @Resource = @resource,
                        @LockMode = 'Exclusive',
                        @LockOwner = 'Session',
                        @LockTimeout = 0;

                    SELECT @result;
                    """;

                var parameter = command.CreateParameter();

                parameter.ParameterName = "@resource";

                parameter.Value = "SengeleWeeklyBlessing";

                command.Parameters.Add(parameter);

                var result = await command.ExecuteScalarAsync(
                    cancellationToken);

                if (result == null ||
                    result == DBNull.Value ||
                    Convert.ToInt32(result) < 0)
                {
                    return;
                }

                try
                {
                    _logger.LogInformation(
                        "Processing weekly blessings for {WeekStart}.",
                        weekStart);

                    await blessingService.SendWeekAsync(
                        weekStart,
                        cancellationToken);
                }
                finally
                {
                    command.CommandText = """
                        EXEC sp_releaseapplock
                            @Resource = @resource,
                            @LockOwner = 'Session';
                        """;

                    await command.ExecuteNonQueryAsync(
                        CancellationToken.None);
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }

        // ==========================================
        // SEATTLE TIME ZONE
        // WINDOWS AND AZURE COMPATIBILITY
        // ==========================================

        private static TimeZoneInfo? GetSeattleTimeZone()
        {
            string[] timeZoneIds =
            {
                "America/Los_Angeles",
                "Pacific Standard Time"
            };

            foreach (string id in timeZoneIds)
            {
                if (TimeZoneInfo.TryFindSystemTimeZoneById(
                    id,
                    out var timeZone))
                {
                    return timeZone;
                }
            }

            return null;
        }
    }
}