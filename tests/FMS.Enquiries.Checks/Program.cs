using System.Data.Common;
using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using FMS.Controllers;
using FMS.Models;
using FMS.Services;
using FMS.Security;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// A real HTTP/SQL Server check runner with no extra test packages.
// Uses an isolated LocalDB database; never opens the application's FMS_DB database.
if (args.Contains("--workflow-unit"))
{
    WorkflowChecks.Transitions();
    return;
}
if (args.Contains("--recommendation-unit", StringComparer.Ordinal))
{
    var unitAssertions = 0;
    await RecommendationChecks.PureAsync((condition, message) =>
    {
        if (!condition) throw new InvalidOperationException("FAILED: " + message);
        unitAssertions++; Console.WriteLine("PASS: " + message);
    });
    Console.WriteLine($"All {unitAssertions} recommendation unit checks passed.");
    return;
}
var repository = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(repository, "FMS/FMS.csproj")))
    repository = Directory.GetParent(repository)?.FullName ?? throw new InvalidOperationException("Cannot locate the FMS repository.");
var databaseName = $"FMS_EnquiryChecks_{Guid.NewGuid():N}";
var databaseFile = Path.GetFullPath(Path.Combine(repository, "tests/FMS.Enquiries.Checks/obj", databaseName + ".mdf"));
var connection = $"Server=(LocalDB)\\MSSQLLocalDB;Database={databaseName};AttachDbFilename={databaseFile};Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15";
var failures = new FailureInterceptor();
var options = new DbContextOptionsBuilder<DB>().UseSqlServer(connection).Options;
await using var setup = new DB(options);
WebApplication? app = null;
var assertions = 0;
var completed = false;

void Check(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + message);
    assertions++;
    Console.WriteLine("PASS: " + message);
}

try
{
    await setup.Database.MigrateAsync();
    Check(!setup.Database.HasPendingModelChanges(), "Migration snapshot matches the current model");
    Check((await setup.Database.GetAppliedMigrationsAsync()).Any(name => name.EndsWith("CustomerEnquiryManagement")), "Enquiry migration applies to a fresh database");
    // Verify rollback and re-application without touching the pre-existing schema.
    var migrator = setup.GetService<IMigrator>();
    await migrator.MigrateAsync("20261110055906_ContractAndMilestoneTracking");
    await migrator.MigrateAsync();
    Check(await setup.CustomerEnquiries.CountAsync() == 0, "Enquiry migration rolls back and reapplies successfully");
    foreach (var (seedId, role) in new[] { (1, UserRole.Customer), (2, UserRole.Customer), (3, UserRole.Admin), (4, UserRole.Freelancer) })
    {
        var user = new User { FullName = $"Test {role} {seedId}", Email = $"test{seedId}@example.test", NormalizedEmail = $"TEST{seedId}@EXAMPLE.TEST", PasswordHash = "unused-test-auth", Role = role, CreatedAtUtc = DateTime.UtcNow };
        setup.Users.Add(user);
        await setup.SaveChangesAsync();
        if (user.Id != seedId) throw new InvalidOperationException("Unexpected test identity sequence.");
    }

    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ContentRootPath = Path.Combine(repository, "FMS"),
        ApplicationName = typeof(EnquiriesController).Assembly.GetName().Name,
        EnvironmentName = "Development"
    });
    builder.Logging.ClearProviders();
    builder.WebHost.UseUrls("http://127.0.0.1:0");
    builder.Services.AddControllersWithViews().AddApplicationPart(typeof(EnquiriesController).Assembly);
    builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
    builder.Services.AddDbContext<DB>(configuration => configuration.UseSqlServer(connection).AddInterceptors(failures));
    builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>("Test", _ => { })
        .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, options => FmsAuthentication.ConfigureCookie(options, development: true));
    builder.Services.AddFmsAuthorization();
    builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
    builder.Services.AddScoped<AccountAdministrationService>();
    builder.Services.AddSingleton<PrivateFileStorage>();
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddScoped<NotificationService>();
    builder.Services.AddScoped<FreelancerRecommendationService>();
    builder.Services.AddScoped<ISemanticMatcher, UnavailableSemanticMatcher>();
    builder.Services.AddOptions<RecommendationOptions>();
    builder.Services.AddRateLimiter(options => options.AddFixedWindowLimiter("recommendations", limiter =>
    { limiter.PermitLimit = 1000; limiter.Window = TimeSpan.FromMinutes(1); }));
    app = builder.Build();
    app.UseStaticFiles();
    app.UseAuthentication();
    app.UseAuthorization();
    app.UseRateLimiter();
    app.MapControllerRoute("default", "{controller=Home}/{action=Index}/{id?}");
    await app.StartAsync();
    var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
    HttpClient Client(string? actor)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };
        if (actor is not null) client.DefaultRequestHeaders.Add("X-Test-Actor", actor);
        return client;
    }
    using var customer = Client("1:Customer");
    using var other = Client("2:Customer");
    using var admin = Client("3:Admin");
    using var freelancer = Client("4:Freelancer");
    using var anonymous = Client(null);

    async Task<string> Get(HttpClient client, string url, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();
        if (response.StatusCode != expected) throw new InvalidOperationException($"GET {url}: expected {expected}, got {response.StatusCode}. {html[..Math.Min(500, html.Length)]}");
        return html;
    }
    string Field(string html, string name)
    {
        var match = Regex.Match(html, $"<input[^>]*name=\"{Regex.Escape(name)}\"[^>]*value=\"([^\"]*)\"", RegexOptions.IgnoreCase);
        if (!match.Success) throw new InvalidOperationException($"Missing form field: {name}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
    async Task<HttpResponseMessage> Post(HttpClient client, string url, string page, Dictionary<string, string> data)
    {
        var html = await Get(client, page);
        data["__RequestVerificationToken"] = Field(html, "__RequestVerificationToken");
        return await client.PostAsync(url, new FormUrlEncodedContent(data));
    }
    Dictionary<string, string> EnquiryData(string subject = "Payment question") => new()
    {
        ["Subject"] = subject, ["Description"] = "Please help me understand my project payment.", ["Category"] = "Billing", ["Priority"] = "High"
    };
    async Task<CustomerEnquiry> Record(int id)
    {
        await using var db = new DB(options);
        return await db.CustomerEnquiries.AsNoTracking().Include(enquiry => enquiry.Replies).SingleAsync(enquiry => enquiry.CustomerEnquiryId == id);
    }
    string Version(CustomerEnquiry enquiry) => Convert.ToBase64String(enquiry.RowVersion);
    async Task<string> ChangeStatus(HttpClient client, int id, string status, string? version = null)
    {
        var response = await Post(client, $"/Enquiries/UpdateStatus/{id}", $"/Enquiries/Details/{id}", new() { ["Status"] = status, ["RowVersion"] = version ?? Version(await Record(id)) });
        Check(response.StatusCode == HttpStatusCode.Redirect, $"Status action {status} returns to the enquiry");
        return await Get(client, $"/Enquiries/Details/{id}");
    }

    if (args.Contains("--client-labels", StringComparer.Ordinal))
    {
        const string dashboardUrl = "/Account/CustomerDashboard";
        const string email = "newclient@example.test";
        var password = "Test!" + Guid.NewGuid().ToString("N");
        var registration = await Get(anonymous, "/Account/Register?role=Customer");
        Check(Regex.IsMatch(registration, "<option value=\"Customer\" selected[^>]*>Client"), "Existing registration links select the Client option");
        using var signup = await Post(anonymous, "/Account/Register", "/Account/Register", new()
        {
            ["FullName"] = "New account", ["Email"] = email, ["Role"] = "Customer",
            ["Password"] = password, ["ConfirmPassword"] = password
        });
        Check(signup.StatusCode == HttpStatusCode.Redirect && signup.Headers.Location?.OriginalString == dashboardUrl,
            "Client registration still redirects to the existing dashboard");
        Check(await setup.Users.AnyAsync(user => user.Email == email && user.Role == UserRole.Customer),
            "Client registration stores the existing account role");
        Check((await Get(anonymous, dashboardUrl)).Contains("Client workspace"), "Signed-in client sees the Client workspace");
        using var logout = await Post(anonymous, "/Account/Logout", dashboardUrl, new());
        Check(logout.StatusCode == HttpStatusCode.Redirect, "Client logout still works");
        Check((await Get(anonymous, "/Account/Login")).Contains("Choose Client or Freelancer"), "Login shows the Client role name");
        using var login = await Post(anonymous, "/Account/Login", "/Account/Login", new() { ["Email"] = email, ["Password"] = password });
        Check(login.StatusCode == HttpStatusCode.Redirect && login.Headers.Location?.OriginalString == dashboardUrl,
            "Client login still redirects to the existing dashboard");
        Check((await Get(anonymous, "/Account/EditProfile")).Contains(">Client<"), "Profile shows the Client role name");
        Check((await Get(anonymous, "/Jobs/Create")).Contains("Post a job"), "Client still has access to job posting");
        Check((await Get(admin, "/Admin?roleFilter=Customer")).Contains(">Clients</option>"), "Existing admin filter displays Clients");
        Check((await Get(admin, "/Enquiries")).Contains("Client enquiries"), "Admin enquiries use Client wording");

        var superAdmin = new User { FullName = "Test administrator", Email = "labels-admin@example.test",
            NormalizedEmail = "LABELS-ADMIN@EXAMPLE.TEST", PasswordHash = "unused-test-auth", Role = UserRole.SuperAdmin };
        setup.Users.Add(superAdmin);
        await setup.SaveChangesAsync();
        using var oversight = Client($"{superAdmin.Id}:SuperAdmin");
        const string accountDetailsUrl = "/SuperAdmin/Details/1";
        Check((await Get(oversight, accountDetailsUrl)).Contains(">Client</option>"), "SuperAdmin role editor displays Client");
        using var roleUpdate = await Post(oversight, "/SuperAdmin/UpdateRole/1", accountDetailsUrl,
            new() { ["Role"] = "Freelancer", ["ExpectedVersion"] = "0", ["Reason"] = "Test the role editor" });
        Check(roleUpdate.StatusCode == HttpStatusCode.Redirect && await setup.Users.AnyAsync(user => user.Id == 1 && user.Role == UserRole.Freelancer),
            "SuperAdmin can still change a client account role");
        Check((await Get(oversight, "/SuperAdmin/Audit")).Contains("Role: Client &rarr; Freelancer"), "Audit history displays Client for the existing role value");

        Console.WriteLine($"\nAll {assertions} client label and database checks passed.");
        completed = true;
        return;
    }

    if (args.Contains("--workflow-http"))
    {
        await WorkflowChecks.HttpAsync(customer, freelancer, other, admin, options);
        completed = true;
        return;
    }

    if (args.Contains("--reviews-only", StringComparer.Ordinal))
    {
        await ReviewChecks.RunAsync(customer, other, admin, freelancer, anonymous, options, failures, Check);
        Console.WriteLine($"\nAll {assertions} review and database checks passed.");
        completed = true;
        return;
    }

    Check((await anonymous.GetAsync("/Enquiries")).StatusCode == HttpStatusCode.Unauthorized, "Anonymous visitors cannot access enquiries");
    Check((await freelancer.GetAsync("/Enquiries")).StatusCode == HttpStatusCode.Forbidden, "Freelancers cannot access the customer support module");
    Check((await admin.GetAsync("/Enquiries/Create")).StatusCode == HttpStatusCode.Forbidden, "Admins cannot submit enquiries as customers");
    Check((await Get(customer, "/Enquiries")).Contains("Every answer starts"), "Customer empty state renders");
    Check((await Get(admin, "/Enquiries")).Contains("Your inbox is all clear"), "Admin empty state renders");
    var invalid = EnquiryData();
    invalid["Subject"] = " "; invalid["Description"] = ""; invalid["Category"] = "999";
    var validation = await Post(customer, "/Enquiries/Create", "/Enquiries/Create", invalid);
    Check(validation.StatusCode == HttpStatusCode.OK && (await validation.Content.ReadAsStringAsync()).Contains("Choose a valid category"), "Invalid and blank enquiry fields render helpful errors");
    Check(await setup.CustomerEnquiries.CountAsync() == 0, "Invalid submissions do not create records");
    var created = await Post(customer, "/Enquiries/Create", "/Enquiries/Create", EnquiryData());
    Check(created.StatusCode == HttpStatusCode.Redirect, "Creating an enquiry redirects after saving");
    var id = int.Parse(created.Headers.Location!.OriginalString.Split('/').Last());
    var detailsUrl = $"/Enquiries/Details/{id}";
    Check((await Get(customer, detailsUrl)).Contains("was submitted"), "Creation success feedback is visible");
    Check((await Get(other, detailsUrl, HttpStatusCode.NotFound)).Contains("not available to your account"), "Another customer cannot view an enquiry");
    foreach (var route in new[] { "Edit", "Delete" })
        Check((await other.GetAsync($"/Enquiries/{route}/{id}")).StatusCode == HttpStatusCode.NotFound, $"Another customer cannot open the {route} form");
    foreach (var action in new[] { "Reply", "Edit", "Delete", "UpdateStatus" })
    {
        var denied = await Post(other, $"/Enquiries/{action}/{id}", "/Enquiries/Create", new() { ["Content"] = "Unauthorized", ["RowVersion"] = Version(await Record(id)), ["Status"] = "Closed" });
        Check(denied.StatusCode == HttpStatusCode.NotFound, $"Another customer cannot {action} an enquiry");
    }
    var noToken = await customer.PostAsync($"/Enquiries/UpdateStatus/{id}", new FormUrlEncodedContent(new Dictionary<string, string> { ["Status"] = "Closed" }));
    var tokenErrorHtml = await noToken.Content.ReadAsStringAsync();
    Check(noToken.StatusCode == HttpStatusCode.BadRequest && tokenErrorHtml.Contains("This form has expired"), $"Missing anti-forgery token shows a friendly error page ({(int)noToken.StatusCode})");

    var originalVersion = Version(await Record(id));
    var edit = EnquiryData("Updated payment question"); edit["RowVersion"] = originalVersion;
    var edited = await Post(customer, $"/Enquiries/Edit/{id}", $"/Enquiries/Edit/{id}", edit);
    Check(edited.StatusCode == HttpStatusCode.Redirect && (await Record(id)).Subject.StartsWith("Updated"), "Customers can edit an unanswered open enquiry");
    edit["Subject"] = "Stale edit must not persist";
    var stale = await Post(customer, $"/Enquiries/Edit/{id}", $"/Enquiries/Edit/{id}", edit);
    Check((await stale.Content.ReadAsStringAsync()).Contains("This enquiry changed") && (await Record(id)).Subject.StartsWith("Updated"), "Stale forms cannot overwrite newer changes");
    await ChangeStatus(customer, id, "Resolved");
    Check((await Record(id)).Status == EnquiryStatus.Open, "Customers cannot mark enquiries resolved");
    await ChangeStatus(admin, id, "999");
    Check((await Record(id)).Status == EnquiryStatus.Open, "Invalid admin status is rejected");

    var replyVersion = Version(await Record(id));
    var staffReply = await Post(admin, $"/Enquiries/Reply/{id}", detailsUrl, new() { ["Content"] = "We are reviewing your payment.", ["RowVersion"] = replyVersion });
    Check(staffReply.StatusCode == HttpStatusCode.Redirect && (await Record(id)).Status == EnquiryStatus.InProgress, "Staff reply saves and starts progress");
    var duplicate = await Post(admin, $"/Enquiries/Reply/{id}", detailsUrl, new() { ["Content"] = "Duplicate must not be saved", ["RowVersion"] = replyVersion });
    Check((await duplicate.Content.ReadAsStringAsync()).Contains("This enquiry changed") && (await Record(id)).Replies.Count == 1, "Duplicate or stale reply cannot be inserted");
    Check((await Record(id)).Replies.Single().IsStaffReply, "Staff reply identity is recorded by the server");
    Check((await customer.GetAsync($"/Enquiries/Edit/{id}")).StatusCode == HttpStatusCode.Redirect, "Enquiries with replies cannot be edited");
    Check((await customer.GetAsync($"/Enquiries/Delete/{id}")).StatusCode == HttpStatusCode.Redirect, "Enquiries with replies cannot be deleted");
    await ChangeStatus(admin, id, "Resolved");
    var followUp = await Post(customer, $"/Enquiries/Reply/{id}", detailsUrl, new() { ["Content"] = "I still need help, please.", ["RowVersion"] = Version(await Record(id)) });
    Check(followUp.StatusCode == HttpStatusCode.Redirect && (await Record(id)).Status == EnquiryStatus.Open, "Customer follow-up reopens a resolved enquiry");
    Check(!(await Record(id)).Replies.Last().IsStaffReply, "Customer cannot impersonate a staff reply");
    await ChangeStatus(customer, id, "Closed");
    var closedReply = await Post(customer, $"/Enquiries/Reply/{id}", detailsUrl, new() { ["Content"] = "Preserve this unsent message", ["RowVersion"] = Version(await Record(id)) });
    var closedHtml = await closedReply.Content.ReadAsStringAsync();
    Check(closedHtml.Contains("Your unsent reply") && closedHtml.Contains("Preserve this unsent message") && (await Record(id)).Replies.Count == 2, "Closed conversations reject replies and preserve their text");
    await ChangeStatus(customer, id, "Open");

    var failedText = "Please preserve this reply after a database failure.";
    var validReplyHtml = await Get(customer, detailsUrl);
    failures.FailWrites = true;
    var saveFailure = await customer.PostAsync($"/Enquiries/Reply/{id}", new FormUrlEncodedContent(new Dictionary<string, string>
    {
        ["Content"] = failedText, ["RowVersion"] = Version(await Record(id)), ["__RequestVerificationToken"] = Field(validReplyHtml, "__RequestVerificationToken")
    }));
    failures.FailWrites = false;
    var failureHtml = await saveFailure.Content.ReadAsStringAsync();
    Check(saveFailure.StatusCode == HttpStatusCode.OK && failureHtml.Contains("could not be saved") && failureHtml.Contains(failedText), "Database write failure preserves the reply with feedback");
    Check((await Record(id)).Replies.Count == 2 && (await Record(id)).Status == EnquiryStatus.Open, "Failed reply leaves no partial database changes");

    var hostile = EnquiryData("<script>alert('x')</script>");
    var escapedRecord = await Post(customer, "/Enquiries/Create", "/Enquiries/Create", hostile);
    var escapedId = int.Parse(escapedRecord.Headers.Location!.OriginalString.Split('/').Last());
    var escapedHtml = await Get(customer, $"/Enquiries/Details/{escapedId}");
    Check(escapedHtml.Contains("&lt;script&gt;") && !escapedHtml.Contains("<script>alert"), "Enquiry content is HTML encoded");
    var confirmation = await Get(customer, $"/Enquiries/Delete/{escapedId}");
    Check(confirmation.Contains("This action cannot be undone"), "Deleting an enquiry requires a confirmation page");
    Check((await Record(escapedId)).CustomerEnquiryId == escapedId, "Opening delete confirmation does not change data");
    var deleted = await Post(customer, $"/Enquiries/Delete/{escapedId}", $"/Enquiries/Delete/{escapedId}", new() { ["RowVersion"] = Version(await Record(escapedId)) });
    Check(deleted.StatusCode == HttpStatusCode.Redirect && !await setup.CustomerEnquiries.AnyAsync(enquiry => enquiry.CustomerEnquiryId == escapedId), "Confirmed delete removes only the selected unanswered enquiry");
    Check((await Get(customer, "/Enquiries")).Contains("was deleted"), "Deletion success feedback is visible");

    var now = DateTime.UtcNow;
    for (var index = 0; index < 12; index++)
        setup.CustomerEnquiries.Add(new CustomerEnquiry { CustomerId = 1, Subject = $"Pagination enquiry {index}", Description = "Pagination and search verification.", CreatedAtUtc = now.AddMinutes(index), UpdatedAtUtc = now.AddMinutes(index) });
    setup.CustomerEnquiries.Add(new CustomerEnquiry { CustomerId = 2, Subject = "Other customer private enquiry", Description = "This must not appear in customer one's inbox.", CreatedAtUtc = now, UpdatedAtUtc = now });
    await setup.SaveChangesAsync();
    var firstPage = await Get(customer, "/Enquiries");
    Check(firstPage.Contains("Page 1 of 2") && !firstPage.Contains("Other customer private enquiry"), "Customer inbox is paginated and scoped to its owner");
    Check((await Get(customer, "/Enquiries?page=999")).Contains("Page 2 of 2"), "Out-of-range pages are clamped safely");
    Check((await Get(customer, "/Enquiries?status=Closed")).Contains("No matching conversations"), "Empty filtered inbox renders the filtered state");
    Check((await Get(customer, $"/Enquiries?search=ENQ-{id:D5}")).Contains("1 result"), "Reference search finds the correct enquiry");
    Check((await Get(admin, "/Enquiries?search=test2%40example.test")).Contains("Other customer private enquiry"), "Admins can search across customers by email");
    failures.FailReads = true;
    var unavailable = await customer.GetAsync("/Enquiries");
    failures.FailReads = false;
    Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable && (await unavailable.Content.ReadAsStringAsync()).Contains("temporarily unavailable"), "Database read failure renders a friendly 503 page");
    Check((await Get(customer, "/css/enquiries.css")).Contains(".enquiry-stats"), "Enquiry stylesheet is served");
    Check((await Get(customer, "/js/enquiries.js")).Contains("data-enquiry-form"), "Enquiry interaction script is served");
    await ReviewChecks.RunAsync(customer, other, admin, freelancer, anonymous, options, failures, Check);
    await RecommendationChecks.PureAsync(Check);
    await RecommendationChecks.HttpAsync(customer, other, admin, freelancer, anonymous, options, failures, Check);
    await SuperAdminChecks.RunAsync(customer, admin, freelancer, anonymous, options, failures, Check);
    Console.WriteLine($"\nAll {assertions} checks passed.");
    completed = true;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    Environment.ExitCode = 1;
}
finally
{
    if (app is not null) { await app.StopAsync(); await app.DisposeAsync(); }
    // Only the database uniquely generated by this process can be removed here.
    if (!databaseName.StartsWith("FMS_EnquiryChecks_", StringComparison.Ordinal) || setup.Database.GetDbConnection().Database != databaseName)
        throw new InvalidOperationException("Refusing to clean up an unexpected database.");
    try { await setup.Database.EnsureDeletedAsync(); }
    catch (Exception exception) when (!completed) { Console.Error.WriteLine($"Test database cleanup failed: {exception.Message}"); }
}

public sealed class TestAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var actor = Request.Headers["X-Test-Actor"].ToString().Split(':');
        if (actor.Length != 2) return await Context.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        var claims = new[] { new Claim(ClaimTypes.NameIdentifier, actor[0]), new Claim(ClaimTypes.Name, $"Test {actor[1]}"), new Claim(ClaimTypes.Role, actor[1]) };
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name)), Scheme.Name));
    }
}

public sealed class FailureInterceptor : DbCommandInterceptor
{
    public bool FailReads { get; set; }
    public bool FailWrites { get; set; }
    public bool FailAuditWrites { get; set; }
    public int AuditWriteFailures { get; private set; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (FailAuditWrites && command.CommandText.Contains("INSERT INTO [AccountAudits]", StringComparison.Ordinal))
        {
            AuditWriteFailures++;
            throw new TimeoutException("Simulated audit write failure.");
        }
        if (FailReads || (FailWrites && (command.CommandText.Contains("[EnquiryReplies]", StringComparison.Ordinal)
            || command.CommandText.Contains("[Reviews]", StringComparison.Ordinal) || command.CommandText.Contains("[ReviewModerations]", StringComparison.Ordinal))
            && (command.CommandText.Contains("INSERT ", StringComparison.Ordinal) || command.CommandText.Contains("MERGE ", StringComparison.Ordinal)
                || command.CommandText.Contains("UPDATE ", StringComparison.Ordinal))))
            throw new TimeoutException("Simulated database failure for enquiry verification.");
        return ValueTask.FromResult(result);
    }
}
