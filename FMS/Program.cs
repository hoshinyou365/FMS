global using FMS.Controllers;
global using FMS;
global using FMS.Models;
global using FMS.Security;
using Microsoft.AspNetCore.Authentication.Cookies;//use to set up cookie authentication
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;//connect database, migration, and query data
using System.Security.Claims;
using FMS.Services;
using System.Threading.RateLimiting;
using System.Globalization;

var malaysiaCulture = CultureInfo.GetCultureInfo("en-MY");
CultureInfo.DefaultThreadCurrentCulture = malaysiaCulture;
CultureInfo.DefaultThreadCurrentUICulture = malaysiaCulture;

var builder = WebApplication.CreateBuilder(args);//used to configure the application, add services, and build the app
builder.Services.AddControllersWithViews();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        FmsAuthentication.ConfigureCookie(options, builder.Environment.IsDevelopment());
    });
builder.Services.AddFmsAuthorization();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.Configure<PasswordResetEmailOptions>(
    builder.Configuration.GetSection(PasswordResetEmailOptions.SectionName));
builder.Services.AddScoped<PasswordResetEmailSender>();
builder.Services.AddScoped<AccountAdministrationService>();
builder.Services.AddScoped<PrivilegedAccountProvisioner>();
builder.Services.AddScoped<DemoDataSeeder>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddOptions<PayPalOptions>()
    .Bind(builder.Configuration.GetSection(PayPalOptions.SectionName))
    .Validate(options => options.Mode is "Sandbox" or "Live", "PayPal:Mode must be Sandbox or Live.")
    .Validate(options => System.Text.RegularExpressions.Regex.IsMatch(options.Currency ?? "", "^[A-Z]{3}$"), "PayPal:Currency must be a three-letter uppercase currency code.")
    .Validate(options => options.PlatformCommissionPercent is >= 0m and <= 100m, "PayPal:PlatformCommissionPercent must be between 0 and 100.")
    .ValidateOnStart();
builder.Services.AddHttpClient<PayPalApiClient>(client => client.Timeout = TimeSpan.FromSeconds(45));
builder.Services.AddScoped<FreelancerPayoutService>();
builder.Services.AddHttpClient("Gemini", client => client.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddScoped<GeminiProfileIntroductionService>();
builder.Services.AddScoped<GeminiMarketingContentService>();
builder.Services.AddSingleton<PrivateFileStorage>();
builder.Services.AddSingleton<DuitNowQrStorage>();
builder.Services.AddHostedService<NotificationReminderService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddMemoryCache(options => options.SizeLimit = 2000);
builder.Services.AddOptions<RecommendationOptions>().BindConfiguration("Recommendations")
    .Validate(options => options.Weights.IsValid(), "Recommendation weights must be finite, non-negative, and include relevance or skills.")
    .Validate(options => options.TimeoutSeconds is >= 1 and <= 30 && !string.IsNullOrWhiteSpace(options.EmbeddingModel), "Configure an embedding model and a timeout between 1 and 30 seconds.")
    .ValidateOnStart();
builder.Services.AddHttpClient("RecommendationEmbeddings", client => client.Timeout = TimeSpan.FromSeconds(35))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<ISemanticMatcher, OpenAiSemanticMatcher>();
builder.Services.AddScoped<FreelancerRecommendationService>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("password-reset", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 5,
            Window = TimeSpan.FromMinutes(15),
            QueueLimit = 0
        }));
    options.AddPolicy("recommendations", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
    options.AddPolicy("ai-content", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(10), QueueLimit = 0 }));
});
var connectionString = builder.Configuration.GetConnectionString("FMS")
    ?? throw new InvalidOperationException("ConnectionStrings:FMS is not configured.");
builder.Services.AddSqlServer<DB>(connectionString);
var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<DB>();
    await db.Database.MigrateAsync();

    var serviceCategories = new (string Name, string Description)[]
    {
        ("Graphic Design", "Branding, illustration, and visual design."),
        ("Web Development", "Websites, apps, and software development."),
        ("Writing", "Copywriting, editing, and content creation."),
        ("Video & Animation", "Video production, editing, and animation."),
        ("Digital Marketing", "Social media, advertising, and growth."),
        ("Business", "Business support, consulting, and administration.")
    };
    foreach (var (name, description) in serviceCategories)
    {
        if (!await db.Categories.AnyAsync(category => category.CategoryName == name))
        {
            db.Categories.Add(new Category { CategoryName = name, Description = description });
        }
    }

    await db.SaveChangesAsync();

    await scope.ServiceProvider.GetRequiredService<PrivilegedAccountProvisioner>().ProvisionAsync();

    // Demo records are created only for local Development runs. The seeder is idempotent
    // and preserves every existing user and database record.
    if (app.Environment.IsDevelopment())
    {
        await scope.ServiceProvider.GetRequiredService<DemoDataSeeder>().SeedAsync();
    }
}

app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.Run();
