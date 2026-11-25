global using FMS.Controllers;
global using FMS;
global using FMS.Models;
using Microsoft.AspNetCore.Authentication.Cookies;//use to set up cookie authentication
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;//connect database, migration, and query data
using System.Security.Claims;
using FMS.Services;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);//used to configure the application, add services, and build the app
builder.Services.AddControllersWithViews();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.Cookie.Name = "FMS.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = async context =>
        {
            var userIdValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!int.TryParse(userIdValue, out var userId))
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }

            var db = context.HttpContext.RequestServices.GetRequiredService<DB>();
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(account => account.Id == userId);
            var roleClaim = context.Principal?.FindFirstValue(ClaimTypes.Role);
            if (user is null || roleClaim != user.Role.ToString())
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            }
        };
    });
builder.Services.AddAuthorization();
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddSingleton<PrivateFileStorage>();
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
    options.AddPolicy("recommendations", context => RateLimitPartition.GetFixedWindowLimiter(
        context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});
builder.Services.AddSqlServer<DB>($@"
    Data Source=(LocalDB)\MSSQLLocalDB;
    AttachDbFilename={builder.Environment.ContentRootPath}\FMS_DB.mdf;
    Database=FMS_DB;
    Trusted_Connection=True;
    TrustServerCertificate=True;
");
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

    var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
    var adminEmail = configuration["FMS_ADMIN_EMAIL"]?.Trim();
    var adminPassword = configuration["FMS_ADMIN_PASSWORD"];
    var adminName = configuration["FMS_ADMIN_NAME"]?.Trim();
    var hasAdminSettings = !string.IsNullOrWhiteSpace(adminEmail)
        || !string.IsNullOrWhiteSpace(adminPassword)
        || !string.IsNullOrWhiteSpace(adminName);

    if (hasAdminSettings)
    {
        if (string.IsNullOrWhiteSpace(adminEmail)
            || string.IsNullOrWhiteSpace(adminPassword)
            || string.IsNullOrWhiteSpace(adminName)
            || adminPassword.Length < 12
            || !System.Net.Mail.MailAddress.TryCreate(adminEmail, out _))
        {
            throw new InvalidOperationException(
                "Set FMS_ADMIN_EMAIL, FMS_ADMIN_PASSWORD (at least 12 characters), and FMS_ADMIN_NAME to provision an admin account.");
        }

        var normalizedEmail = adminEmail.ToUpperInvariant();
        var existingAdmin = await db.Users.SingleOrDefaultAsync(user => user.NormalizedEmail == normalizedEmail);
        if (existingAdmin is null)
        {
            var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();
            var admin = new User
            {
                FullName = adminName,
                Email = adminEmail,
                NormalizedEmail = normalizedEmail,
                PasswordHash = "",
                Role = UserRole.Admin,
                CreatedAtUtc = DateTime.UtcNow
            };
            admin.PasswordHash = passwordHasher.HashPassword(admin, adminPassword);
            db.Users.Add(admin);
            await db.SaveChangesAsync();
        }
        else if (existingAdmin.Role != UserRole.Admin)
        {
            throw new InvalidOperationException(
                "FMS_ADMIN_EMAIL belongs to a non-admin account. Use a different email to provision an admin.");
        }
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
