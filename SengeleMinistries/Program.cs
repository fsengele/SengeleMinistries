using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using Stripe;
using System.Globalization;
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
// Protect private feed URL from default HTTP logging.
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
// Shipping rates and carrier integration.
// Environment validation is handled inside ShippoService.
// =========================================================

builder.Services
    .AddHttpClient<ShippoService>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .RemoveAllLoggers();


// =========================================================
// STRIPE TAX SERVICE
// Automatic sales tax calculation for shop orders.
// Uses a separate StripeShop secret key.
// =========================================================

builder.Services.AddScoped<StripeTaxService>();


// =========================================================
// ARTIFICIAL INTELLIGENCE SERVICE
// Sengele Ministries AI Assistant
// =========================================================

builder.Services
    .AddHttpClient<IAIService, AIService>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(60);
    })
    .RemoveAllLoggers();


// =========================================================
// AI INSPIRATION SERVICE
// Automatic Prayer and Hope messages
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
// SIGNALR REAL-TIME COMMUNICATION
// =========================================================

builder.Services.AddSignalR(options =>
{
    // Maximum incoming message size: 32 KB.

    options.MaximumReceiveMessageSize = 32 * 1024;

    // Prevent exposure of internal server errors.

    options.EnableDetailedErrors = false;
});


// =========================================================
// AI RATE LIMITING
// Protect the AI endpoint from excessive requests.
// =========================================================

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode =
        StatusCodes.Status429TooManyRequests;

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
    });


// =========================================================
// AUTHORIZATION
// =========================================================

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(
        "AdminOnly",
        policy =>
            policy.RequireClaim("IsAdmin", "true"));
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
// English = default
// French = second language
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
// AUTHENTICATION / AUTHORIZATION
// =========================================================

app.UseAuthentication();


// =========================================================
// AI RATE LIMITING MIDDLEWARE
// Must run after routing and authentication.
// =========================================================

app.UseRateLimiter();

app.UseAuthorization();


// =========================================================
// STATIC FILES
// =========================================================

app.MapStaticAssets();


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