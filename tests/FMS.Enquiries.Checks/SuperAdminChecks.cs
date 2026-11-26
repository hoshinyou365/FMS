using System.Net;
using System.Text.RegularExpressions;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;

internal static class SuperAdminChecks
{
    public static async Task RunAsync(HttpClient customer, HttpClient admin, HttpClient freelancer, HttpClient anonymous,
        DbContextOptions<DB> options, FailureInterceptor failures, Action<bool, string> check)
    {
        var password = "Test!" + Guid.NewGuid().ToString("N");
        var hasher = new PasswordHasher<User>();
        async Task<User> Seed(string name, UserRole role, AccountStatus status = AccountStatus.Active)
        {
            await using var db = new DB(options);
            var user = new User { FullName = name, Email = name + "@example.test", NormalizedEmail = (name + "@example.test").ToUpperInvariant(),
                PasswordHash = "", Role = role, AccountStatus = status, CreatedAtUtc = DateTime.UtcNow };
            user.PasswordHash = hasher.HashPassword(user, password);
            db.Users.Add(user); await db.SaveChangesAsync(); return user;
        }
        async Task<User> Record(int id)
        {
            await using var db = new DB(options);
            return await db.Users.AsNoTracking().SingleAsync(user => user.Id == id);
        }
        async Task<int> AuditCount()
        {
            await using var db = new DB(options);
            return await db.AccountAudits.CountAsync();
        }
        HttpClient CookieClient(CookieContainer? cookies = null) => new(new HttpClientHandler { AllowAutoRedirect = false, CookieContainer = cookies ?? new() }) { BaseAddress = customer.BaseAddress };
        HttpClient HeaderClient(User actor)
        {
            var client = CookieClient(); client.DefaultRequestHeaders.Add("X-Test-Actor", $"{actor.Id}:{actor.Role}"); return client;
        }
        async Task<string> Get(HttpClient client, string url)
        {
            using var response = await client.GetAsync(url);
            var html = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException($"SuperAdmin GET {url}: {response.StatusCode}; {html[..Math.Min(html.Length, 500)]}");
            return html;
        }
        string Token(string html) => WebUtility.HtmlDecode(Regex.Match(html, "<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        async Task<HttpResponseMessage> Post(HttpClient client, string url, string page, Dictionary<string, string> fields)
        {
            fields["__RequestVerificationToken"] = Token(await Get(client, page));
            return await client.PostAsync(url, new FormUrlEncodedContent(fields));
        }
        async Task<HttpResponseMessage> Role(HttpClient actor, int id, UserRole role, string reason = "Approved role change", long? version = null) =>
            await Post(actor, $"/SuperAdmin/UpdateRole/{id}", $"/SuperAdmin/Details/{id}", new()
            { ["Role"] = role.ToString(), ["Reason"] = reason, ["ExpectedVersion"] = (version ?? (await Record(id)).AuthorizationVersion).ToString() });
        async Task<HttpResponseMessage> Status(HttpClient actor, int id, AccountStatus status) =>
            await Post(actor, $"/SuperAdmin/UpdateStatus/{id}", $"/SuperAdmin/Details/{id}", new()
            { ["Status"] = status.ToString(), ["Reason"] = "Approved status change", ["ExpectedVersion"] = (await Record(id)).AuthorizationVersion.ToString() });
        async Task<HttpResponseMessage> Login(HttpClient client, User user) =>
            await Post(client, "/Account/Login", "/Account/Login", new() { ["Email"] = user.Email, ["Password"] = password });

        // The real SQL constraint and cookie flow, rather than only forged test principals.
        var owner = await Seed("SuperAdminOwner", UserRole.SuperAdmin);
        var target = await Seed("SuperAdminTarget", UserRole.Customer);
        using var super = HeaderClient(owner);
        var checksBefore = await AuditCount();
        foreach (var (client, label, expected) in new[]
        {
            (anonymous, "anonymous", HttpStatusCode.Unauthorized), (customer, "Customer", HttpStatusCode.Forbidden),
            (freelancer, "Freelancer", HttpStatusCode.Forbidden), (admin, "Admin", HttpStatusCode.Forbidden), (super, "SuperAdmin", HttpStatusCode.OK)
        })
        {
            foreach (var url in new[] { "/SuperAdmin", "/SuperAdmin/Audit", $"/SuperAdmin/Details/{target.Id}" })
                check((await client.GetAsync(url)).StatusCode == expected, $"{label} access to {url} is enforced");
        }
        foreach (var path in new[] { "/Admin", "/Admin/Projects", "/Admin/Payments", "/Enquiries", "/Reviews/Moderation" })
            check((await super.GetAsync(path)).StatusCode == HttpStatusCode.OK, "SuperAdmin inherits " + path);
        foreach (var path in new[] { "/Jobs/Create", "/Enquiries/Create", "/Reviews/Eligible", "/Account/CustomerDashboard", "/Account/FreelancerDashboard" })
            check((await super.GetAsync(path)).StatusCode == HttpStatusCode.Forbidden, "SuperAdmin cannot perform marketplace action " + path);
        check((await super.GetAsync("/Reviews")).Headers.Location?.OriginalString == "/Reviews/Moderation", "SuperAdmin review entry redirects to moderation");
        check((await super.GetAsync("/Account/Dashboard")).Headers.Location?.OriginalString == "/SuperAdmin", "SuperAdmin workspace redirects correctly");
        check((await admin.GetAsync("/Admin")).StatusCode == HttpStatusCode.OK, "Existing Admin dashboard remains accessible");

        foreach (var forged in new[] { "Admin", "SuperAdmin", "4", "999" })
        {
            var response = await Post(anonymous, "/Account/Register", "/Account/Register", new()
            { ["FullName"] = "Forged registration", ["Email"] = "forged" + forged + "@example.test", ["Password"] = password, ["ConfirmPassword"] = password, ["Role"] = forged });
            check(response.StatusCode == HttpStatusCode.OK && (await response.Content.ReadAsStringAsync()).Contains("Choose Customer or Freelancer"), "Public registration rejects forged role " + forged);
        }
        await using (var db = new DB(options)) check(!await db.Users.AnyAsync(user => user.FullName == "Forged registration"), "Forged registrations create no accounts");
        var escalated = await Post(admin, "/Admin/UpdateRole", "/Admin", new()
        { ["id"] = target.Id.ToString(), ["Role"] = "SuperAdmin", ["Reason"] = "Attempt privilege escalation", ["ExpectedVersion"] = "0" });
        check(escalated.StatusCode == HttpStatusCode.Forbidden, "Admin cannot assign a privileged role through its own endpoint");
        var touched = await Post(admin, "/Admin/UpdateRole", "/Admin", new()
        { ["id"] = owner.Id.ToString(), ["Role"] = "Customer", ["Reason"] = "Attempt privileged demotion", ["ExpectedVersion"] = "0" });
        check(touched.StatusCode == HttpStatusCode.Forbidden, "Admin cannot demote SuperAdmin");
        var adminAccount = await Record(3);
        check((await Post(admin, "/Admin/UpdateRole", "/Admin", new()
        { ["id"] = "3", ["Role"] = "Customer", ["Reason"] = "Attempt Admin demotion", ["ExpectedVersion"] = adminAccount.AuthorizationVersion.ToString() })).StatusCode == HttpStatusCode.Forbidden, "Admin cannot change an Admin account");
        check((await Post(admin, $"/SuperAdmin/UpdateRole/{target.Id}", "/Admin", new() { ["Role"] = "Admin", ["Reason"] = "Direct endpoint attempt", ["ExpectedVersion"] = "0" })).StatusCode == HttpStatusCode.Forbidden, "Admin cannot invoke SuperAdmin management endpoints");
        check((await Post(admin, $"/SuperAdmin/UpdateStatus/{target.Id}", "/Admin", new() { ["Status"] = "Suspended", ["Reason"] = "Direct status attempt", ["ExpectedVersion"] = "0" })).StatusCode == HttpStatusCode.Forbidden, "Admin cannot invoke the account suspension endpoint");
        foreach (var (client, page, label) in new[] { (customer, "/Account/EditProfile", "Customer"), (freelancer, "/Account/EditProfile", "Freelancer"), (anonymous, "/Account/Login", "anonymous") })
            check((await Post(client, $"/SuperAdmin/UpdateRole/{target.Id}", page, new() { ["Role"] = "SuperAdmin", ["Reason"] = "Forged direct promotion", ["ExpectedVersion"] = "0" })).StatusCode == (label == "anonymous" ? HttpStatusCode.Unauthorized : HttpStatusCode.Forbidden), label + " cannot invoke role management directly");
        check((await super.PostAsync($"/SuperAdmin/UpdateRole/{target.Id}", new FormUrlEncodedContent(new Dictionary<string, string> { ["Role"] = "Admin" }))).StatusCode == HttpStatusCode.BadRequest, "Management rejects requests without antiforgery tokens");
        check((await super.GetAsync($"/SuperAdmin/UpdateRole/{target.Id}")).StatusCode == HttpStatusCode.MethodNotAllowed, "Role changes cannot be made with GET");
        check((await Role(super, target.Id, (UserRole)999)).StatusCode == HttpStatusCode.BadRequest, "Undefined role values are rejected");
        check((await Role(super, target.Id, UserRole.Admin, "   ")).StatusCode == HttpStatusCode.BadRequest, "Blank audit reasons are rejected");
        check((await Role(super, target.Id, target.Role)).StatusCode == HttpStatusCode.BadRequest, "Unchanged role submissions are rejected without an audit event");
        check((await Post(super, $"/SuperAdmin/UpdateStatus/{target.Id}", $"/SuperAdmin/Details/{target.Id}", new() { ["Status"] = "999", ["Reason"] = "Undefined status attempt", ["ExpectedVersion"] = "0" })).StatusCode == HttpStatusCode.BadRequest, "Undefined account status is rejected");
        check((await Post(super, $"/SuperAdmin/UpdateRole/{target.Id}", $"/SuperAdmin/Details/{target.Id}", new() { ["Role"] = "Admin", ["Reason"] = "Missing account version" })).StatusCode == HttpStatusCode.BadRequest, "Account changes require the current target version");
        check((await Role(super, owner.Id, UserRole.Admin)).StatusCode == HttpStatusCode.Conflict, "Last active SuperAdmin cannot be demoted");
        check((await Status(super, owner.Id, AccountStatus.Suspended)).StatusCode == HttpStatusCode.Conflict, "Last active SuperAdmin cannot be suspended");
        check(await AuditCount() == checksBefore, "Rejected changes produce no successful-change audit records");

        using var targetCookie = CookieClient();
        check((await Login(targetCookie, target)).StatusCode == HttpStatusCode.Redirect, "Active account can sign in through real cookie authentication");
        var oldVersion = target.AuthorizationVersion;
        check((await Role(super, target.Id, UserRole.Admin)).StatusCode == HttpStatusCode.Redirect, "SuperAdmin can promote Customer to Admin");
        check((await targetCookie.GetAsync("/Account/Dashboard")).StatusCode == HttpStatusCode.Unauthorized, "Role change rejects an existing authentication cookie");
        var firstAudit = await AuditCount();
        check((await Role(super, target.Id, UserRole.Freelancer, version: oldVersion)).StatusCode == HttpStatusCode.Conflict && await AuditCount() == firstAudit, "Stale account version cannot overwrite a newer role");
        check((await Role(super, target.Id, UserRole.SuperAdmin)).StatusCode == HttpStatusCode.Redirect, "SuperAdmin can appoint another SuperAdmin");
        check((await Role(super, owner.Id, UserRole.Customer)).StatusCode == HttpStatusCode.BadRequest, "SuperAdmin cannot change its own role when peers exist");
        check((await Status(super, owner.Id, AccountStatus.Suspended)).StatusCode == HttpStatusCode.BadRequest, "SuperAdmin cannot suspend itself when peers exist");
        check((await Role(super, target.Id, UserRole.Freelancer)).StatusCode == HttpStatusCode.Redirect, "SuperAdmin can demote privileged account to Freelancer");
        await using (var db = new DB(options)) check(await db.FreelancerProfiles.AnyAsync(profile => profile.FreelancerId == target.Id), "Destination freelancer profile is created");
        check((await Role(super, target.Id, UserRole.Customer)).StatusCode == HttpStatusCode.Redirect, "SuperAdmin can restore Customer role");
        await using (var db = new DB(options)) check(await db.CustomerProfiles.AnyAsync(profile => profile.CustomerId == target.Id) && await db.FreelancerProfiles.AnyAsync(profile => profile.FreelancerId == target.Id), "Role changes preserve both marketplace profiles");
        // Keep an untouched old cookie while the account is suspended and reactivated.
        var jar = new CookieContainer(); using var stale = CookieClient(jar);
        await Login(stale, target);
        check((await Status(super, target.Id, AccountStatus.Suspended)).StatusCode == HttpStatusCode.Redirect, "SuperAdmin can suspend an account");
        using var blockedLogin = CookieClient();
        var blocked = await Login(blockedLogin, target);
        check(blocked.StatusCode == HttpStatusCode.OK && (await blockedLogin.GetAsync("/Account/Dashboard")).StatusCode == HttpStatusCode.Unauthorized, "Suspended accounts cannot sign in");
        check((await Status(super, target.Id, AccountStatus.Active)).StatusCode == HttpStatusCode.Redirect, "SuperAdmin can reactivate an account");
        check((await stale.GetAsync("/Account/Dashboard")).StatusCode == HttpStatusCode.Unauthorized, "Reactivation cannot revive an old authentication cookie");
        using var suspendedSession = CookieClient(); await Login(suspendedSession, target);
        await Status(super, target.Id, AccountStatus.Suspended);
        check((await suspendedSession.GetAsync("/Account/Dashboard")).StatusCode == HttpStatusCode.Unauthorized, "Suspension rejects an existing cookie on its next request");
        await Status(super, target.Id, AccountStatus.Active);
        using var roleRestored = CookieClient(); await Login(roleRestored, target);
        await Role(super, target.Id, UserRole.Freelancer); await Role(super, target.Id, UserRole.Customer);
        check((await roleRestored.GetAsync("/Account/Dashboard")).StatusCode == HttpStatusCode.Unauthorized, "Restoring an earlier role cannot revive its previous session");
        using var profileClient = CookieClient(); await Login(profileClient, target);
        var profile = await Post(profileClient, "/Account/EditProfile", "/Account/EditProfile", new()
        { ["FullName"] = target.FullName, ["Email"] = target.Email, ["Role"] = "SuperAdmin", ["AccountStatus"] = "Suspended", ["AuthorizationVersion"] = "900" });
        var afterProfile = await Record(target.Id);
        check(profile.StatusCode == HttpStatusCode.Redirect && afterProfile.Role == UserRole.Customer && afterProfile.AccountStatus == AccountStatus.Active && afterProfile.AuthorizationVersion != 900, "Profile overposting cannot change role, status or authorization version");
        var ordinary = await Post(admin, "/Admin/UpdateRole", "/Admin", new()
        { ["id"] = target.Id.ToString(), ["Role"] = "Freelancer", ["Reason"] = "Ordinary marketplace administration", ["ExpectedVersion"] = afterProfile.AuthorizationVersion.ToString() });
        check(ordinary.StatusCode == HttpStatusCode.Redirect && (await Record(target.Id)).Role == UserRole.Freelancer, "Existing Admin retains Customer/Freelancer role management");
        using var ownerCookie = CookieClient();
        var ownerLogin = await Login(ownerCookie, owner);
        check(ownerLogin.Headers.Location?.OriginalString == "/SuperAdmin" && (await ownerCookie.GetAsync("/SuperAdmin")).StatusCode == HttpStatusCode.OK, "SuperAdmin login issues a working cookie and redirects to its dashboard");

        var beforeFailure = await Record(target.Id); var countBeforeFailure = await AuditCount();
        var failureForm = new Dictionary<string, string> { ["Role"] = "Admin", ["Reason"] = "Audit write failure check", ["ExpectedVersion"] = beforeFailure.AuthorizationVersion.ToString(), ["__RequestVerificationToken"] = Token(await Get(super, $"/SuperAdmin/Details/{target.Id}")) };
        var injectedBefore = failures.AuditWriteFailures;
        failures.FailAuditWrites = true;
        try { check((await super.PostAsync($"/SuperAdmin/UpdateRole/{target.Id}", new FormUrlEncodedContent(failureForm))).StatusCode == HttpStatusCode.Redirect, "Audit write failure returns recoverable account feedback"); }
        finally { failures.FailAuditWrites = false; }
        var afterFailure = await Record(target.Id);
        check(failures.AuditWriteFailures == injectedBefore + 1 && afterFailure.Role == beforeFailure.Role && afterFailure.AuthorizationVersion == beforeFailure.AuthorizationVersion && await AuditCount() == countBeforeFailure, "Audit failure rolls back the account update and session version atomically");
        var adminFailureForm = new Dictionary<string, string> { ["id"] = target.Id.ToString(), ["Role"] = "Customer", ["Reason"] = "Admin audit failure check", ["ExpectedVersion"] = beforeFailure.AuthorizationVersion.ToString(), ["__RequestVerificationToken"] = Token(await Get(admin, "/Admin")) };
        failures.FailAuditWrites = true;
        try { check((await admin.PostAsync("/Admin/UpdateRole", new FormUrlEncodedContent(adminFailureForm))).StatusCode == HttpStatusCode.Redirect, "Admin audit failure returns recoverable dashboard feedback"); }
        finally { failures.FailAuditWrites = false; }
        check(failures.AuditWriteFailures == injectedBefore + 2 && (await Record(target.Id)).Role == beforeFailure.Role && await AuditCount() == countBeforeFailure, "Admin role change also rolls back when its audit cannot be written");
        await using (var db = new DB(options))
        {
            var entry = await db.AccountAudits.FirstAsync();
            check(entry.ActorUserId == owner.Id && entry.TargetUserId == target.Id && entry.PreviousRole == UserRole.Customer && entry.NewRole == UserRole.Admin && entry.Reason == "Approved role change" && entry.OccurredAtUtc > DateTime.UtcNow.AddHours(-1), "Audit captures actor, target, previous/new values, reason and UTC time");
        }
        check((await Get(super, "/SuperAdmin/Audit?search=Ordinary%20marketplace")).Contains("Ordinary marketplace administration"), "Audit history supports reason search");
        check((await Get(super, "/SuperAdmin?role=SuperAdmin&status=Active&search=SuperAdminOwner")).Contains("1 results"), "Dashboard combines account search, role and status filters");
        for (var i = 0; i < 21; i++) await Seed("SuperAdminPage" + i, UserRole.Customer);
        check((await Get(super, "/SuperAdmin?search=SuperAdminPage&page=999")).Contains("Page 2 of 2"), "Account pagination clamps excessive page numbers");
        await using (var db = new DB(options))
        {
            for (var i = 0; i < 21; i++) db.AccountAudits.Add(new AccountAudit { ActorUserId = owner.Id, TargetUserId = target.Id, Action = "RoleChanged", PreviousRole = UserRole.Customer, NewRole = UserRole.Freelancer, PreviousStatus = AccountStatus.Active, NewStatus = AccountStatus.Active, Reason = "Audit pagination fixture", OccurredAtUtc = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        check((await Get(super, "/SuperAdmin/Audit?search=Audit%20pagination%20fixture&page=999")).Contains("Page 2 of 2"), "Audit pagination is bounded and preserves search");
        check((await super.PostAsync("/SuperAdmin/Audit", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode == HttpStatusCode.MethodNotAllowed, "Audit history exposes no write action");
        await using (var db = new DB(options))
        {
            var immutable = await db.AccountAudits.FirstAsync(); immutable.Reason = "Attempt to rewrite history";
            var refused = false;
            try { await db.SaveChangesAsync(); }
            catch (InvalidOperationException) { refused = true; }
            check(refused, "Application refuses to update audit history");
        }
        await using (var db = new DB(options))
        {
            db.AccountAudits.Remove(await db.AccountAudits.FirstAsync());
            var refused = false;
            try { await db.SaveChangesAsync(); }
            catch (InvalidOperationException) { refused = true; }
            check(refused, "Application refuses to delete audit history");
        }

        // Two independent requests concurrently try to demote each other. The transaction lock
        // serializes them, and the loser must re-read its now-demoted actor before writing.
        var peer = await Seed("SuperAdminPeer", UserRole.SuperAdmin); using var peerClient = HeaderClient(peer);
        var ownerVersion = (await Record(owner.Id)).AuthorizationVersion; var peerVersion = peer.AuthorizationVersion;
        var ownerFields = new Dictionary<string, string> { ["Role"] = "Admin", ["Reason"] = "Concurrent peer demotion", ["ExpectedVersion"] = peerVersion.ToString(), ["__RequestVerificationToken"] = Token(await Get(super, $"/SuperAdmin/Details/{peer.Id}")) };
        var peerFields = new Dictionary<string, string> { ["Role"] = "Admin", ["Reason"] = "Concurrent owner demotion", ["ExpectedVersion"] = ownerVersion.ToString(), ["__RequestVerificationToken"] = Token(await Get(peerClient, $"/SuperAdmin/Details/{owner.Id}")) };
        var race = await Task.WhenAll(super.PostAsync($"/SuperAdmin/UpdateRole/{peer.Id}", new FormUrlEncodedContent(ownerFields)), peerClient.PostAsync($"/SuperAdmin/UpdateRole/{owner.Id}", new FormUrlEncodedContent(peerFields)));
        await using (var db = new DB(options)) check(race.Count(response => response.StatusCode == HttpStatusCode.Redirect) == 1 && race.Count(response => response.StatusCode == HttpStatusCode.Forbidden) == 1 && await db.Users.CountAsync(user => user.Role == UserRole.SuperAdmin && user.AccountStatus == AccountStatus.Active) == 1, "Concurrent demotions preserve one active SuperAdmin and reject the demoted actor");

        var currentOwner = await Record(owner.Id); var currentPeer = await Record(peer.Id);
        var winner = currentOwner.Role == UserRole.SuperAdmin ? currentOwner : currentPeer;
        using var winnerClient = HeaderClient(winner);
        var secondPeer = await Seed("SuperAdminSuspensionPeer", UserRole.SuperAdmin); using var secondClient = HeaderClient(secondPeer);
        var suspendPeer = new Dictionary<string, string> { ["Status"] = "Suspended", ["Reason"] = "Concurrent peer suspension", ["ExpectedVersion"] = secondPeer.AuthorizationVersion.ToString(), ["__RequestVerificationToken"] = Token(await Get(winnerClient, $"/SuperAdmin/Details/{secondPeer.Id}")) };
        var suspendOwner = new Dictionary<string, string> { ["Status"] = "Suspended", ["Reason"] = "Concurrent owner suspension", ["ExpectedVersion"] = winner.AuthorizationVersion.ToString(), ["__RequestVerificationToken"] = Token(await Get(secondClient, $"/SuperAdmin/Details/{winner.Id}")) };
        var suspensionRace = await Task.WhenAll(winnerClient.PostAsync($"/SuperAdmin/UpdateStatus/{secondPeer.Id}", new FormUrlEncodedContent(suspendPeer)), secondClient.PostAsync($"/SuperAdmin/UpdateStatus/{winner.Id}", new FormUrlEncodedContent(suspendOwner)));
        await using (var db = new DB(options)) check(suspensionRace.Count(response => response.StatusCode == HttpStatusCode.Redirect) == 1 && suspensionRace.Count(response => response.StatusCode == HttpStatusCode.Forbidden) == 1 && await db.Users.CountAsync(user => user.Role == UserRole.SuperAdmin && user.AccountStatus == AccountStatus.Active) == 1, "Concurrent suspensions preserve one active SuperAdmin and reject the suspended actor");

        await ProvisioningChecks(options, check);
        // Rolling back must refuse to erase SuperAdmin assignments or audit history.
        await using (var db = new DB(options))
        {
            try { await db.GetService<IMigrator>().MigrateAsync("20261125155550_ReciprocalProjectReviewsAndFinalSubmission"); check(false, "Unsafe SuperAdmin migration rollback is refused"); }
            catch (SqlException) { check(await db.AccountAudits.AnyAsync() && await db.Users.AnyAsync(user => user.Role == UserRole.SuperAdmin), "Migration rollback preserves privileged assignments and audit history"); }
        }
    }

    private static async Task ProvisioningChecks(DbContextOptions<DB> options, Action<bool, string> check)
    {
        var hasher = new PasswordHasher<User>();
        var secret = "Generated!" + Guid.NewGuid().ToString("N");
        IConfiguration Configuration(params (string, string?)[] values) => new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(pair => pair.Item1, pair => pair.Item2)).Build();
        var settings = Configuration(("FMS_SUPERADMIN_EMAIL", "provisioned-super@example.test"), ("FMS_SUPERADMIN_NAME", "Provisioned Super"), ("FMS_SUPERADMIN_PASSWORD", secret),
            ("FMS_ADMIN_EMAIL", "provisioned-admin@example.test"), ("FMS_ADMIN_NAME", "Provisioned Admin"), ("FMS_ADMIN_PASSWORD", secret));
        await using (var db = new DB(options)) await new PrivilegedAccountProvisioner(db, hasher, settings).ProvisionAsync();
        string originalHash;
        await using (var db = new DB(options))
        {
            var user = await db.Users.SingleAsync(user => user.Email == "provisioned-super@example.test"); originalHash = user.PasswordHash;
            check(user.Role == UserRole.SuperAdmin && hasher.VerifyHashedPassword(user, originalHash, secret) != PasswordVerificationResult.Failed && await db.Users.AnyAsync(user => user.Email == "provisioned-admin@example.test" && user.Role == UserRole.Admin), "Configuration provisions both privileged roles with hashed passwords");
        }
        settings["FMS_SUPERADMIN_PASSWORD"] = "Changed!" + Guid.NewGuid().ToString("N");
        await using (var db = new DB(options)) await new PrivilegedAccountProvisioner(db, hasher, settings).ProvisionAsync();
        await using (var db = new DB(options)) check(await db.Users.CountAsync(user => user.Email == "provisioned-super@example.test") == 1 && (await db.Users.SingleAsync(user => user.Email == "provisioned-super@example.test")).PasswordHash == originalHash, "Repeated provisioning does not duplicate users or reset passwords");
        var conflict = Configuration(("FMS_SUPERADMIN_EMAIL", "test1@example.test"), ("FMS_SUPERADMIN_NAME", "Conflicting Super"), ("FMS_SUPERADMIN_PASSWORD", secret));
        await using (var db = new DB(options))
        {
            string? message = null;
            try { await new PrivilegedAccountProvisioner(db, hasher, conflict).ProvisionAsync(); }
            catch (InvalidOperationException exception) { message = exception.Message; }
            check(message is not null && !message.Contains(secret) && (await db.Users.SingleAsync(user => user.Id == 1)).Role == UserRole.Customer, "Provisioning conflict neither promotes the account nor exposes its secret");
        }
        var invalid = Configuration(("FMS_ADMIN_EMAIL", "partial-admin@example.test"), ("FMS_ADMIN_NAME", "Partial Admin"), ("FMS_ADMIN_PASSWORD", secret), ("FMS_SUPERADMIN_NAME", "Incomplete"));
        await using (var db = new DB(options))
        {
            var refused = false;
            try { await new PrivilegedAccountProvisioner(db, hasher, invalid).ProvisionAsync(); }
            catch (InvalidOperationException) { refused = true; }
            check(refused && !await db.Users.AnyAsync(user => user.Email == "partial-admin@example.test"), "Invalid configuration cannot partially provision a privileged account");
        }
    }
}
