using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;

namespace SengeleMinistries.Services
{
    public class InspirationBackgroundService : BackgroundService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;
        private readonly ILogger<InspirationBackgroundService> _logger;

        private static readonly string[] Contexts =
        {
            "General",
            "Home",
            "About",
            "Events",
            "Messages",
            "Contact",
            "Donate"
        };

        private static readonly string[] Languages =
        {
            "fr", "en"
        };

        private readonly Dictionary<string, DateTime> _nextAttempt = new();

        private DateTime _nextCleanupUtc = DateTime.MinValue;

        public InspirationBackgroundService(
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            ILogger<InspirationBackgroundService> logger)
        {
            _scopeFactory = scopeFactory;
            _configuration = configuration;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(
            CancellationToken stoppingToken)
        {
            _logger.LogInformation(
                "Inspiration background service started.");

            try
            {
                await Task.Delay(
                    TimeSpan.FromSeconds(30),
                    stoppingToken);

                while (!stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        if (_configuration.GetValue<bool>("AI:Enabled") &&
                            _configuration.GetValue<bool>(
                                "AI:Inspiration:Enabled"))
                        {
                            await GenerateInspirationsAsync(
                                stoppingToken);
                        }

                        if (_configuration.GetValue<bool>(
                                "AI:Inspiration:CleanupEnabled") &&
                            DateTime.UtcNow >= _nextCleanupUtc)
                        {
                            await CleanupOldInspirationsAsync(
                                stoppingToken);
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
                            "Inspiration background cycle failed. Error type: {ErrorType}",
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
                "Inspiration background service stopped.");
        }

        // ==========================================
        // RETENTION OF OLD AI-GENERATED INSPIRATIONS
        // ==========================================

        private async Task CleanupOldInspirationsAsync(
            CancellationToken cancellationToken)
        {
            // Retry on a later cycle if the weekly sender is busy
            // or if the database is temporarily unavailable.
            _nextCleanupUtc = DateTime.UtcNow.AddMinutes(5);

            int retentionDays = Math.Clamp(
                _configuration.GetValue<int>(
                    "AI:Inspiration:RetentionDays", 30),
                7,
                365);

            DateTime now = DateTime.UtcNow;
            DateTime cutoff = now.AddDays(-retentionDays);

            await using var scope =
                _scopeFactory.CreateAsyncScope();

            var db = scope.ServiceProvider
                .GetRequiredService<ApplicationDbContext>();

            await db.Database.OpenConnectionAsync(
                cancellationToken);

            try
            {
                await using var command =
                    db.Database.GetDbConnection().CreateCommand();

                // Use the same SQL Server lock as the weekly
                // sender so a message cannot be deleted while
                // the weekly service is selecting or sending it.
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
                    // Preserve manually written content, unpublished
                    // drafts, delivery history and the five most
                    // recent published AI messages per language,
                    // context and category, even during an AI outage.
                    int deleted = await db.InspirationMessages
                        .Where(m =>
                            m.IsAIGenerated &&
                            m.IsApproved &&
                            m.IsPublished &&
                            m.PublishedAt != null &&
                            m.CreatedAt < cutoff &&
                            m.PublishedAt < cutoff &&
                            !db.WeeklyBlessingDeliveries.Any(d =>
                                d.InspirationMessageId == m.Id) &&
                            db.InspirationMessages.Count(newer =>
                                newer.Language == m.Language &&
                                newer.Context == m.Context &&
                                newer.Category == m.Category &&
                                newer.IsAIGenerated &&
                                newer.IsApproved &&
                                newer.IsPublished &&
                                newer.PublishedAt != null &&
                                newer.PublishedAt <= now &&
                                (newer.PublishedAt > m.PublishedAt ||
                                    (newer.PublishedAt == m.PublishedAt &&
                                     newer.Id > m.Id))) >= 5)
                        .ExecuteDeleteAsync(cancellationToken);

                    _nextCleanupUtc = DateTime.UtcNow.AddDays(1);

                    _logger.LogInformation(
                        "Inspiration cleanup completed. Deleted: {Deleted}, RetentionDays: {RetentionDays}",
                        deleted,
                        retentionDays);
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

        private async Task GenerateInspirationsAsync(
            CancellationToken cancellationToken)
        {
            int intervalHours = Math.Clamp(
                _configuration.GetValue<int>(
                    "AI:Inspiration:IntervalHours", 3),
                1,
                24);

            int initialMessageCount = Math.Clamp(
                _configuration.GetValue<int>(
                    "AI:Inspiration:InitialMessageCount", 5),
                2,
                10);

            foreach (string language in Languages)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (_nextAttempt.TryGetValue(
                            language, out DateTime nextAttempt) &&
                        nextAttempt > DateTime.UtcNow)
                    {
                        continue;
                    }

                    using var scope = _scopeFactory.CreateScope();

                    var db = scope.ServiceProvider
                        .GetRequiredService<ApplicationDbContext>();

                    var inspirationService = scope.ServiceProvider
                        .GetRequiredService<AIInspirationService>();

                    await db.Database.OpenConnectionAsync(
                        cancellationToken);

                    try
                    {
                        await using var command =
                            db.Database.GetDbConnection()
                                .CreateCommand();

                        command.CommandText =
                            "DECLARE @result int; " +
                            "EXEC @result = sp_getapplock " +
                            "@Resource = @resource, " +
                            "@LockMode = 'Exclusive', " +
                            "@LockOwner = 'Session', " +
                            "@LockTimeout = 0; " +
                            "SELECT @result;";

                        var parameter = command.CreateParameter();

                        parameter.ParameterName = "@resource";

                        parameter.Value =
                            "SengeleInspiration:" + language;

                        command.Parameters.Add(parameter);

                        int lockResult = Convert.ToInt32(
                            await command.ExecuteScalarAsync(
                                cancellationToken));

                        if (lockResult < 0)
                        {
                            continue;
                        }

                        try
                        {
                            // =====================================
                            // PHASE 1: INITIAL INSPIRATIONS
                            // =====================================

                            int publishedCount =
                                await db.InspirationMessages
                                    .AsNoTracking()
                                    .CountAsync(m =>
                                        m.Language == language &&
                                        m.Context == "General" &&
                                        m.IsAIGenerated &&
                                        m.IsApproved &&
                                        m.IsPublished &&
                                        m.PublishedAt != null &&
                                        m.PublishedAt <= DateTime.UtcNow,
                                        cancellationToken);

                            var latestMessage =
                                await db.InspirationMessages
                                    .AsNoTracking()
                                    .Where(m =>
                                        m.Language == language &&
                                        m.IsAIGenerated)
                                    .OrderByDescending(m => m.CreatedAt)
                                    .ThenByDescending(m => m.Id)
                                    .FirstOrDefaultAsync(
                                        cancellationToken);

                            if (publishedCount < initialMessageCount)
                            {
                                int missingMessages =
                                    initialMessageCount - publishedCount;

                                _logger.LogInformation(
                                    "Initializing inspirations. Language: {Language}, Missing: {Missing}",
                                    language,
                                    missingMessages);

                                string category =
                                    string.Equals(
                                        latestMessage?.Category,
                                        "Prayer",
                                        StringComparison.OrdinalIgnoreCase)
                                    ? "hope"
                                    : "prayer";

                                // Limit the number of attempts per cycle.
                                _nextAttempt[language] =
                                    DateTime.UtcNow.AddMinutes(5);

                                for (int i = 0;
                                     i < missingMessages;
                                     i++)
                                {
                                    cancellationToken
                                        .ThrowIfCancellationRequested();

                                    if (!_configuration.GetValue<bool>(
                                            "AI:Enabled") ||
                                        !_configuration.GetValue<bool>(
                                            "AI:Inspiration:Enabled"))
                                    {
                                        break;
                                    }

                                    var message =
                                        await inspirationService
                                            .GenerateMessageAsync(
                                                language,
                                                category,
                                                "General",
                                                cancellationToken);

                                    if (message == null)
                                    {
                                        _logger.LogWarning(
                                            "Initial inspiration generation unsuccessful for {Language}.",
                                            language);

                                        break;
                                    }

                                    _logger.LogInformation(
                                        "Initial inspiration saved. ID: {Id}, Language: {Language}, Published: {Published}",
                                        message.Id,
                                        message.Language,
                                        message.IsPublished);

                                    if (!message.IsApproved ||
                                        !message.IsPublished ||
                                        message.PublishedAt == null ||
                                        message.PublishedAt > DateTime.UtcNow)
                                    {
                                        _logger.LogWarning(
                                            "Initial inspiration not published for {Language}.",
                                            language);

                                        break;
                                    }

                                    publishedCount++;

                                    category =
                                        category == "prayer"
                                            ? "hope"
                                            : "prayer";

                                    if (i < missingMessages - 1)
                                    {
                                        await Task.Delay(
                                            TimeSpan.FromSeconds(5),
                                            cancellationToken);
                                    }
                                }

                                if (publishedCount >= initialMessageCount)
                                {
                                    _nextAttempt[language] =
                                        DateTime.UtcNow
                                            .AddHours(intervalHours);

                                    _logger.LogInformation(
                                        "Initial inspirations completed for {Language}.",
                                        language);
                                }
                                else
                                {
                                    _nextAttempt[language] =
                                        DateTime.UtcNow.AddMinutes(5);

                                    _logger.LogInformation(
                                        "Initial inspirations incomplete for {Language}. Next attempt in approximately 5 minutes. Published: {PublishedCount}/{Target}",
                                        language, publishedCount, initialMessageCount);
                                }

                                continue;
                            }

                            // =====================================
                            // PHASE 2: REGULAR GENERATION
                            // =====================================

                            if (latestMessage != null &&
                                latestMessage.CreatedAt
                                    .AddHours(intervalHours) >
                                    DateTime.UtcNow)
                            {
                                continue;
                            }

                            int previousIndex =
                                latestMessage == null
                                    ? -1
                                    : Array.FindIndex(
                                        Contexts,
                                        c => string.Equals(
                                            c,
                                            latestMessage.Context,
                                            StringComparison.OrdinalIgnoreCase));

                            string context =
                                Contexts[
                                    (previousIndex + 1) %
                                    Contexts.Length];

                            string nextCategory =
                                string.Equals(
                                    latestMessage?.Category,
                                    "Prayer",
                                    StringComparison.OrdinalIgnoreCase)
                                ? "hope"
                                : "prayer";

                            _nextAttempt[language] =
                                DateTime.UtcNow
                                    .AddHours(intervalHours);

                            _logger.LogInformation(
                                "Generating inspiration. Language: {Language}, Category: {Category}, Context: {Context}",
                                language,
                                nextCategory,
                                context);

                            var newMessage =
                                await inspirationService
                                    .GenerateMessageAsync(
                                        language,
                                        nextCategory,
                                        context,
                                        cancellationToken);

                            if (newMessage == null)
                            {
                                _logger.LogWarning(
                                    "Inspiration generation unsuccessful for {Language}.",
                                    language);

                                continue;
                            }

                            _logger.LogInformation(
                                "Inspiration saved. ID: {Id}, Language: {Language}, Context: {Context}, Published: {Published}",
                                newMessage.Id,
                                newMessage.Language,
                                newMessage.Context,
                                newMessage.IsPublished);
                        }
                        finally
                        {
                            command.CommandText =
                                "EXEC sp_releaseapplock " +
                                "@Resource = @resource, " +
                                "@LockOwner = 'Session';";

                            await command.ExecuteNonQueryAsync(
                                CancellationToken.None);
                        }
                    }
                    finally
                    {
                        await db.Database.CloseConnectionAsync();
                    }
                }
                catch (OperationCanceledException)
                    when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        "Inspiration cycle failed for {Language}. Error type: {ErrorType}",
                        language,
                        ex.GetType().Name);
                }
            }
        }
    }
}
