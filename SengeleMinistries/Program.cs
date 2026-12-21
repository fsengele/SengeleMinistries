using Microsoft.AspNetCore.Localization;
using Microsoft.EntityFrameworkCore;
using SengeleMinistries.Data;
using SengeleMinistries.Models;
using SengeleMinistries.Services;
using Stripe;
using System.Globalization;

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
// Test mode is enforced inside ShippoService.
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