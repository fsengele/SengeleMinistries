using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Hubs;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using Stripe;
using System.Globalization;
using System.Security.Claims;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);


// =========================================================
// STRIPE PAYMENT CONFIGURATION
// =========================================================

var stripeSecretKey =
    builder.Configuration["Stripe:SecretKey"];

if (!string.IsNullOrWhiteSpace(stripeSecretKey))
{
    StripeConfiguration.ApiKey = stripeSecretKey;
}


// =========================================================
// MVC + LOCALIZATION
// =========================================================

builder.Services.AddLocalization(options =>
{
    options.ResourcesPath = "Resources";
});

builder.Services
    .AddControllersWithViews()
    .AddViewLocalization()
    .AddDataAnnotationsLocalization();


// =========================================================
// ANTIFORGERY SECURITY
// =========================================================

builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "RequestVerificationToken";
});


// =========================================================
// SHOPPING CART SESSION
// =========================================================

builder.Services.AddDistributedMemoryCache();

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(30);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.Name = ".SengeleMinistries.Cart";
});


// =========================================================
// DATABASE - LOCALDB / AZURE SQL SERVER
// =========================================================

var connectionString =
    builder.Configuration.GetConnectionString(
        "DefaultConnection");

if (string.IsNullOrWhiteSpace(connectionString))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "DefaultConnection is not configured.");
    }

    connectionString =
        "Server=(localdb)\\MSSQLLocalDB;" +
        "Database=SengeleMinistries;" +
        "Trusted_Connection=True;" +
        "MultipleActiveResultSets=true;" +
        "TrustServerCertificate=True";
}

builder.Services.AddDbContext<ApplicationDbContext>(
    options =>
        options.UseSqlServer(connectionString)
);


// =========================================================
// EMAIL
// =========================================================

builder.Services.Configure<EmailSettings>(
    builder.Configuration.GetSection("EmailSettings"));

builder.Services.AddTransient<
    IEmailSender,
    MailKitEmailSender>();


// =========================================================
// AWIN AFFILIATE PRODUCT SERVICE
// =========================================================

builder.Services
    .AddHttpClient<AwinProductService>(client =>
    {
        client.Timeout = TimeSpan.FromMinutes(2);
    })
    .RemoveAllLoggers();


// =========================================================
// AWIN AUTOMATIC PRODUCT SYNCHRONIZATION
// =========================================================

builder.Services.AddHostedService<
    AwinSynchronizationService>();


// =========================================================
// INDEXNOW AUTOMATIC SEARCH ENGINE NOTIFICATION
// =========================================================

builder.Services
    .AddHttpClient<IndexNowService>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(15);
    })
    .RemoveAllLoggers();


// =========================================================
// SHIPPO SHIPPING SERVICE
// =========================================================

builder.Services
    .AddHttpClient<ShippoService>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .RemoveAllLoggers();


// =========================================================
// STRIPE TAX SERVICE
// =========================================================

builder.Services.AddScoped<StripeTaxService>();


// =========================================================
// ARTIFICIAL INTELLIGENCE SERVICE
// =========================================================

builder.Services
    .AddHttpClient<IAIService, AIService>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(60);
    })
    .RemoveAllLoggers();


// =========================================================
// AI INSPIRATION SERVICE
// =========================================================

builder.Services
    .AddHttpClient<AIInspirationService>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(60);
    })
    .RemoveAllLoggers();

builder.Services.AddHostedService<
    InspirationBackgroundService>();


// =========================================================
// WEEKLY BLESSING SERVICES
// =========================================================

builder.Services.AddScoped<WeeklyBlessingService>();

builder.Services.AddHostedService<
    WeeklyBlessingBackgroundService>();


// =========================================================
// SENGELE GLOBAL COMMUNITY
// PRIVATE MESSAGING SERVICE
// =========================================================

builder.Services.AddScoped<
    CommunityMessagingService>();

// =========================================================
// SENGELE MESSENGER
// WEB PUSH NOTIFICATION SERVICE
// =========================================================

builder.Services.AddScoped<
    CommunityPushService>();

// =========================================================
// SENGELE MESSENGER
// BACKGROUND WEB PUSH DELIVERY
// =========================================================

builder.Services.AddSingleton<
    CommunityPushQueue>();

builder.Services.AddHostedService<
    CommunityPushBackgroundService>();


// =========================================================
// SENGELE MESSENGER
// SIGNALR REAL-TIME COMMUNICATION
// =========================================================

builder.Services.AddSignalR(options =>
{
    options.MaximumReceiveMessageSize = 32 * 1024;

    options.EnableDetailedErrors = false;
});


// =========================================================
// AI AND COMMUNITY WEB PUSH RATE LIMITING
// =========================================================

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode =
        StatusCodes.Status429TooManyRequests;

    // Limit only the Web Push subscription action.
    // Opt-out, navigation, SignalR and other endpoints remain unrestricted
    // by this global limiter. Existing named policies still apply.

    options.GlobalLimiter =
        PartitionedRateLimiter.Create<HttpContext, string>(context =>
        {
            var action = context.GetEndpoint()?.Metadata
                .GetMetadata<Microsoft.AspNetCore.Mvc.Controllers
                    .ControllerActionDescriptor>();

            if (!HttpMethods.IsPost(context.Request.Method) ||
                action == null ||
                action.ControllerName != "CommunityPush" ||
                action.ActionName != "Subscribe")
            {
                return RateLimitPartition.GetNoLimiter(
                    "community-push-unrestricted");
            }

            var memberIdClaim =
                context.User.FindFirst("MemberId")?.Value;

            var ipAddress =
                context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown";

            var partitionKey =
                context.User.Identity?.IsAuthenticated == true &&
                int.TryParse(
                    memberIdClaim,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int memberId) &&
                memberId > 0
                    ? $"community-push:member:{memberId.ToString(CultureInfo.InvariantCulture)}"
                    : $"community-push:ip:{ipAddress}";

            return RateLimitPartition.GetFixedWindowLimiter(
                partitionKey: partitionKey,
                factory: _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,

                    Window = TimeSpan.FromMinutes(1),

                    QueueLimit = 0,
                    AutoReplenishment = true
                });
        });

    options.AddPolicy("AIChatPolicy", context =>
    {
        var userId = context.User.FindFirst(
            System.Security.Claims.ClaimTypes.NameIdentifier)
            ?.Value;

        var ipAddress =
            context.Connection.RemoteIpAddress?.ToString()
            ?? "unknown";

        var partitionKey =
            context.User.Identity?.IsAuthenticated == true
            && !string.IsNullOrWhiteSpace(userId)
                ? $"member:{userId}"
                : $"ip:{ipAddress}";

        return RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: partitionKey,
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,

                Window = TimeSpan.FromMinutes(1),

                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    options.OnRejected = async (context, cancellationToken) =>
    {
        bool isFrench =
            CultureInfo.CurrentUICulture
                .TwoLetterISOLanguageName == "fr";

        context.HttpContext.Response.StatusCode =
            StatusCodes.Status429TooManyRequests;

        if (context.Lease.TryGetMetadata(
                MetadataName.RetryAfter,
                out var retryAfter))
        {
            context.HttpContext.Response.Headers["Retry-After"] =
                Math.Ceiling(retryAfter.TotalSeconds)
                    .ToString(CultureInfo.InvariantCulture);
        }

        await context.HttpContext.Response.WriteAsJsonAsync(
            new
            {
                success = false,

                message = isFrench
                    ? "Trop de requêtes. Veuillez patienter avant de réessayer."
                    : "Too many requests. Please wait before trying again."
            },
            cancellationToken);
    };
});


// =========================================================
// AZURE STORAGE
// =========================================================

builder.Services.Configure<AzureStorageSettings>(
    builder.Configuration.GetSection("AzureStorage"));

builder.Services.AddSingleton<
    IProfileImageStorage,
    AzureBlobProfileImageStorage>();


// =========================================================
// AUTHENTICATION
// =========================================================

builder.Services
    .AddAuthentication(
        Microsoft.AspNetCore.Authentication.Cookies
            .CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Member/Login";

        options.LogoutPath = "/Member/Logout";

        options.Cookie.HttpOnly = true;

        options.Cookie.SameSite =
            Microsoft.AspNetCore.Http.SameSiteMode.Lax;

        // ==========================================
        // REVALIDATE ADMINISTRATOR SESSIONS
        // ==========================================

        // Only privileged cookies need this extra database check.
        // Ordinary member sessions keep their existing behavior.
        options.Events.OnValidatePrincipal = async context =>
        {
            var principal = context.Principal;

            if (principal == null ||
                !principal.HasClaim("IsAdmin", "true"))
            {
                return;
            }

            // Both identity claims are issued together at login.
            if (!int.TryParse(
                    principal.FindFirst("MemberId")?.Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int memberId) ||
                memberId <= 0 ||
                !int.TryParse(
                    principal.FindFirst(ClaimTypes.NameIdentifier)?.Value,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out int identityMemberId) ||
                identityMemberId != memberId)
            {
                context.RejectPrincipal();

                await context.HttpContext.SignOutAsync(
                    context.Scheme.Name);

                return;
            }

            bool? currentlyAdmin;

            try
            {
                var db = context.HttpContext.RequestServices
                    .GetRequiredService<ApplicationDbContext>();

                // Never rely solely on the role stored in an old cookie.
                currentlyAdmin = await db.Members
                    .AsNoTracking()
                    .Where(m => m.Id == memberId)
                    .Select(m => (bool?)m.IsAdmin)
                    .SingleOrDefaultAsync(
                        context.HttpContext.RequestAborted);
            }
            catch (OperationCanceledException)
                when (context.HttpContext.RequestAborted
                    .IsCancellationRequested)
            {
                context.RejectPrincipal();

                return;
            }
            catch (Exception ex)
            {
                // Fail closed on this request, but do not permanently
                // erase a legitimate session during a database outage.
                context.RejectPrincipal();
                context.ShouldRenew = false;

                var logger = context.HttpContext.RequestServices
                    .GetRequiredService<ILoggerFactory>()
                    .CreateLogger("AdminSessionValidation");

                logger.LogWarning(
                    "Administrator session validation failed ({ErrorType}). Access denied for this request.",
                    ex.GetType().Name);

                return;
            }

            if (!currentlyAdmin.HasValue)
            {
                // The member no longer exists.
                context.RejectPrincipal();

                await context.HttpContext.SignOutAsync(
                    context.Scheme.Name);

                return;
            }

            if (currentlyAdmin.Value)
            {
                // Administrator privileges are still valid.
                return;
            }

            // Privileges were revoked. Keep the legitimate member
            // identity but remove every administrator claim.
            var memberPrincipal = new ClaimsPrincipal(
                principal.Identities.Select(identity =>
                {
                    var updatedIdentity = identity.Clone();

                    foreach (var claim in updatedIdentity
                        .FindAll("IsAdmin").ToArray())
                    {
                        updatedIdentity.RemoveClaim(claim);
                    }

                    return updatedIdentity;
                }));

            context.ReplacePrincipal(memberPrincipal);
            context.ShouldRenew = true;
        };
    });


// =========================================================
// AUTHORIZATION
// =========================================================

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(
        "AdminOnly",
        policy => policy
            .RequireAuthenticatedUser()
            .RequireClaim("IsAdmin", "true"));
});


var app = builder.Build();


// =========================================================
// HTTP PIPELINE
// =========================================================

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");

    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRouting();


// =========================================================
// LANGUAGE / LOCALIZATION
// =========================================================

var supportedCultures = new[]
{
    new CultureInfo("en"),
    new CultureInfo("fr")
};

var localizationOptions =
    new RequestLocalizationOptions
    {
        DefaultRequestCulture =
            new RequestCulture("en"),

        SupportedCultures =
            supportedCultures,

        SupportedUICultures =
            supportedCultures
    };

localizationOptions.RequestCultureProviders =
    new[]
    {
        new CookieRequestCultureProvider()
    };

app.UseRequestLocalization(localizationOptions);


// =========================================================
// SHOPPING CART SESSION
// =========================================================

app.UseSession();


// =========================================================
// AUTHENTICATION
// =========================================================

app.UseAuthentication();


// =========================================================
// RATE LIMITING AND AUTHORIZATION
// =========================================================

app.UseRateLimiter();

app.UseAuthorization();


// =========================================================
// STATIC FILES
// =========================================================

app.MapStaticAssets();


// =========================================================
// SENGELE MESSENGER
// SIGNALR HUB ENDPOINT
// =========================================================

app.MapHub<CommunityMessagingHub>(
    "/hubs/community-messaging",
    options =>
    {
        options.CloseOnAuthenticationExpiration = true;
    })
    .RequireAuthorization();


// =========================================================
// ADMIN AREA ROUTE
// =========================================================

app.MapControllerRoute(
    name: "areas",
    pattern:
        "{area:exists}/{controller=Dashboard}/{action=Index}/{id?}");


// =========================================================
// DEFAULT WEBSITE ROUTE
// =========================================================

app.MapControllerRoute(
    name: "default",
    pattern:
        "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();


// =========================================================
// AUTOMATIC DATABASE MIGRATIONS
// =========================================================

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider
        .GetRequiredService<ApplicationDbContext>();

    db.Database.Migrate();
}


app.Run();