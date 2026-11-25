using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FMS.Models;
using FMS.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

internal static class RecommendationChecks
{
    public static async Task PureAsync(Action<bool, string> check)
    {
        var today = new DateTime(2026, 11, 25);
        var form = new JobRequestFormModel { Title = "SEO content", Description = "Search engine optimization and content", RequiredSkills = "SEO", Budget = 500, DeadlineUtc = today.AddDays(7), ExpectedDays = 7 };
        FreelancerCandidate Candidate(string[]? skills = null, IReadOnlyList<FreelancerOffer>? offers = null) => new()
        {
            Id = 7, Name = "Professional", Active = true, Available = true,
            Skills = skills ?? ["Search engine optimization"], Summary = "Search engine optimization and content",
            Offers = offers ?? [new(1, "SEO content", "SEO content", 250, 3)], CategoryIds = [1]
        };
        var candidate = Candidate();
        check(RecommendationEngine.MatchedSkills(form, candidate).SequenceEqual(["SEO"]), "Skill aliases recognize different wording without inventing skills");
        check(RecommendationEngine.TextSimilarity("SEO content", "Search engine optimization content") > RecommendationEngine.TextSimilarity("SEO content", "video animation"), "Deterministic relevance favors matching professional content");
        check(RecommendationEngine.Exclusion(form, new() { Active = false, Available = true }, today) == "Inactive account", "Inactive accounts are ineligible");
        check(RecommendationEngine.Exclusion(form, new() { Active = true, Available = false }, today) == "Not available for new work", "Unavailable freelancers are ineligible");
        form.CategoryId = 2;
        check(RecommendationEngine.Exclusion(form, candidate, today) == "Service category", "Explicit categories filter before ranking");
        form.CategoryId = null; form.RequireAllSkills = true;
        check(RecommendationEngine.Exclusion(form, Candidate([]), today) == "Required skills are not confirmed", "Profile prose cannot satisfy a strict declared-skill requirement");
        form.RequireAllSkills = false; form.RequiredLanguages = "English";
        check(RecommendationEngine.Exclusion(form, candidate, today) == "Required languages are not confirmed", "Missing language information is unknown and cannot satisfy a required language");
        form.RequiredLanguages = null; form.RequiredTimeZoneId = "UTC";
        check(RecommendationEngine.Exclusion(form, candidate, today) == "Required time zone is not confirmed", "An unknown time zone cannot satisfy an explicit time-zone requirement");
        form.RequiredTimeZoneId = null;
        check(RecommendationEngine.Exclusion(form, Candidate(offers: []), today) is null, "Missing price and delivery remain eligible when those constraints are preferences");
        form.StrictBudget = true;
        check(RecommendationEngine.Exclusion(form, Candidate(offers: []), today) is not null, "Strict budgets require actual price evidence");
        form.StrictDeadline = true;
        var split = Candidate(offers: [new(1, "Cheap but slow", "SEO", 200, 20), new(2, "Fast but expensive", "SEO", 900, 2)]);
        check(RecommendationEngine.Exclusion(form, split, today) is not null, "One offer must satisfy budget and deadline together");
        check(RecommendationEngine.Exclusion(form, candidate, today) is null, "A confirmed offer satisfying all constraints is eligible");
        form.StrictBudget = false; form.StrictDeadline = false;
        var newcomer = RecommendationEngine.Rank(form, candidate, new(), today);
        check(newcomer.VerifiedRating is null && newcomer.Uncertainties.Any(gap => gap.Contains("No verified")) && newcomer.MatchScore > 60, "New freelancers remain competitive and show unknown reputation honestly");
        var unknown = RecommendationEngine.Rank(form, Candidate(offers: []), new(), today);
        check(unknown.BudgetCompatibility.Contains("unknown") && unknown.AvailabilityCompatibility.Contains("unknown"), "Unknown costs and delivery are explained without converting hourly rates into totals");
        var semantic = RecommendationEngine.Rank(form, candidate, new(), today, 0.9);
        check(semantic.MatchScore is >= 0 and <= 100 && semantic.Explanation.Contains("Listed skills"), "Semantic scores combine with grounded explanations and bounded relevance scores");
        var invalid = new JobRequestFormModel { Title = "Valid", Description = "Valid", MinimumBudget = 100, Budget = 50, StrictDeadline = true, RequiredTimeZoneId = "invalid-zone" };
        var errors = new List<ValidationResult>();
        check(!Validator.TryValidateObject(invalid, new ValidationContext(invalid), errors, true) && errors.Count >= 3, "Budget ranges, missing strict deadlines, and invalid time zones are validated");
        check(!new RecommendationWeights { Relevance = double.NaN }.IsValid(), "Non-finite scoring configuration is rejected");
        var minimized = OpenAiSemanticMatcher.Minimize("SEO contact hello@example.test https://example.test +60 123 456 7890");
        check(!minimized.Contains('@') && !minimized.Contains("https") && !minimized.Contains("7890"), "Embedding text strips email addresses, URLs, and phone numbers");

        var settings = Options.Create(new RecommendationOptions { EnableSemanticMatching = true, ApiKey = "synthetic-test-key", TimeoutSeconds = 1 });
        using var cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = 100 });
        var handler = new EmbeddingHandler();
        using var http = new HttpClient(handler);
        var matcher = new OpenAiSemanticMatcher(new FixedHttpClientFactory(http), settings, cache, NullLogger<OpenAiSemanticMatcher>.Instance);
        var scores = await matcher.MatchAsync("SEO", ["SEO expert", "Video"], default);
        check(scores is { Length: 2 } && scores[0] > scores[1], "Embedding response indices are respected when provider results are unordered");
        _ = await matcher.MatchAsync("SEO", ["SEO expert", "Video"], default);
        check(handler.Calls == 1, "Unchanged embedding inputs reuse cached vectors");
        handler.Mode = "failure";
        check(await matcher.MatchAsync("new request failure", ["new profile"], default) is null, "AI HTTP failures return deterministic fallback mode");
        handler.Mode = "malformed";
        check(await matcher.MatchAsync("new request malformed", ["new profile"], default) is null, "Malformed AI payloads return deterministic fallback mode");
        handler.Mode = "incomplete";
        check(await matcher.MatchAsync("new request incomplete", ["new profile"], default) is null, "Partial embeddings cannot produce mixed AI and fallback rankings");
        handler.Mode = "zero";
        check(await matcher.MatchAsync("new request zero", ["new profile"], default) is null, "Zero vectors trigger fallback instead of invalid scores");
        handler.Mode = "timeout";
        check(await matcher.MatchAsync("new request timeout", ["new profile"], default) is null, "AI timeouts trigger deterministic fallback");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        var propagated = false;
        try { await matcher.MatchAsync("cancelled request", ["profile"], cancelled.Token); } catch (OperationCanceledException) { propagated = true; }
        check(propagated, "Client cancellation is propagated rather than disguised as an AI outage");
        var disabled = new OpenAiSemanticMatcher(new FixedHttpClientFactory(http), Options.Create(new RecommendationOptions()), cache, NullLogger<OpenAiSemanticMatcher>.Instance);
        var calls = handler.Calls;
        check(await disabled.MatchAsync("SEO", ["profile"], default) is null && handler.Calls == calls, "Disabled semantic matching never contacts the AI provider");
    }

    public static async Task HttpAsync(HttpClient customer, HttpClient other, HttpClient admin, HttpClient freelancer,
        HttpClient anonymous, DbContextOptions<DB> options, FailureInterceptor failures, Action<bool, string> check)
    {
        await using var db = new DB(options);
        var category = new Category { CategoryName = "Recommendation checks" };
        db.Categories.Add(category);
        var job = new JobRequest { CustomerId = 1, Title = "SEO launch", Description = "Search engine optimization content", Budget = 500,
            RequiredSkills = "SEO", Category = category, DeadlineUtc = DateTime.UtcNow.Date.AddDays(30) };
        db.JobRequests.Add(job);
        for (var index = 0; index < 7; index++)
        {
            var user = new User { FullName = $"Recommendation professional {index}", Email = $"recommendation{index}@example.test", NormalizedEmail = $"RECOMMENDATION{index}@EXAMPLE.TEST", PasswordHash = "unused", Role = UserRole.Freelancer,
                FreelancerProfile = new FreelancerProfile { Description = "SEO content and search engine optimization", ExperienceLevel = ExperienceLevel.Intermediate, Availability = true,
                    Services = [new Service { Category = category, ServiceTitle = "SEO content", Description = "Search engine optimization content", Price = 250, DeliveryDays = 3 }] } };
            db.Users.Add(user);
        }
        await db.SaveChangesAsync();
        var path = $"/Recommendations/Index/{job.JobRequestId}";
        async Task<string> Get(HttpClient client, string url)
        {
            using var response = await client.GetAsync(url);
            var text = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"GET {url}: {response.StatusCode}: {text[..Math.Min(600, text.Length)]}");
            return text;
        }
        async Task<HttpResponseMessage> Post(HttpClient client, string action, Dictionary<string, string>? values = null)
        {
            values ??= new();
            var page = await Get(client, "/Jobs/Create");
            values["__RequestVerificationToken"] = WebUtility.HtmlDecode(Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
            return await client.PostAsync($"/Recommendations/{action}/{job.JobRequestId}", new FormUrlEncodedContent(values));
        }
        check((await anonymous.GetAsync(path)).StatusCode == HttpStatusCode.Unauthorized, "Recommendations require authentication");
        check((await freelancer.GetAsync(path)).StatusCode == HttpStatusCode.Forbidden && (await admin.GetAsync(path)).StatusCode == HttpStatusCode.Forbidden, "Only customers access project recommendations");
        check((await other.GetAsync(path)).StatusCode == HttpStatusCode.NotFound, "Other customers cannot view recommendations for a private project");
        var html = await Get(customer, path);
        check(html.Contains("not a probability") && html.Contains("Refine project requirements"), "Recommendations render score guidance and editable project requirements");
        check((await customer.PostAsync($"/Recommendations/Results/{job.JobRequestId}", new FormUrlEncodedContent(new Dictionary<string, string>()))).StatusCode == HttpStatusCode.BadRequest, "Recommendation API requires an anti-forgery token");
        check((await Post(other, "Results")).StatusCode == HttpStatusCode.NotFound, "Recommendation API enforces project ownership");
        check((await Post(other, "Refine", new() { ["Title"] = "Unauthorized", ["Description"] = "Do not save" })).StatusCode == HttpStatusCode.NotFound, "Requirement updates enforce ownership");
        using var first = await Post(customer, "Results");
        var result = (await first.Content.ReadFromJsonAsync<RecommendationResult>())!;
        check(result.Freelancers.Count == 5 && result.EligibleCount == 7 && result.MatchingMode == "deterministic", "Recommendation API returns only the top five and reports deterministic fallback honestly");
        using var second = await Post(customer, "Results");
        var repeat = (await second.Content.ReadFromJsonAsync<RecommendationResult>())!;
        check(result.Freelancers.Select(item => item.FreelancerId).SequenceEqual(repeat.Freelancers.Select(item => item.FreelancerId)), "Fallback recommendations have stable ordering across refreshes");
        var target = result.Freelancers[0].FreelancerId;
        check((await Post(other, "Invite", new() { ["freelancerId"] = target.ToString() })).StatusCode == HttpStatusCode.NotFound, "Invitations enforce project ownership");
        check((await Post(customer, "Invite", new() { ["freelancerId"] = target.ToString() })).IsSuccessStatusCode, "Clients can explicitly invite a recommended freelancer");
        _ = await Post(customer, "Invite", new() { ["freelancerId"] = target.ToString() });
        check(await db.Notifications.CountAsync(item => item.EventKey == $"recommendation:invite:{job.JobRequestId}:{target}") == 1, "Repeated invitations create one notification");
        var targetProfile = await db.FreelancerProfiles.FindAsync(target);
        targetProfile!.Availability = false; await db.SaveChangesAsync();
        check((await Post(customer, "Invite", new() { ["freelancerId"] = target.ToString() })).StatusCode == HttpStatusCode.BadRequest, "Invitation rechecks current freelancer eligibility");
        var invalid = new Dictionary<string, string> { ["Title"] = "Preserved brief", ["Description"] = "Keep this text", ["MinimumBudget"] = "600", ["Budget"] = "500" };
        using var invalidResponse = await Post(customer, "Refine", invalid);
        var invalidHtml = await invalidResponse.Content.ReadAsStringAsync();
        check(invalidHtml.Contains("Preserved brief") && invalidHtml.Contains("minimum budget") && invalidHtml.Contains("data-autoload=\"false\""), "Invalid refinements preserve input and pause recommendations until saved");
        using var refined = await Post(customer, "Refine", new() { ["Title"] = "SEO launch updated", ["Description"] = "Search optimization", ["RequiredSkills"] = "Unlisted exact skill", ["RequireAllSkills"] = "true" });
        check(refined.StatusCode == HttpStatusCode.Redirect, "Valid refinements save the project requirements");
        using var emptyResponse = await Post(customer, "Results");
        var empty = (await emptyResponse.Content.ReadFromJsonAsync<RecommendationResult>())!;
        check(empty.Freelancers.Count == 0 && empty.Exclusions.ContainsKey("Required skills are not confirmed"), "Empty recommendations explain the limiting eligibility requirement");
        failures.FailReads = true;
        using var unavailable = await customer.GetAsync(path);
        failures.FailReads = false;
        check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable && (await unavailable.Content.ReadAsStringAsync()).Contains("temporarily unavailable"), "Database outages produce a friendly recommendation error page");
        check((await customer.GetAsync("/Freelancers/MatchingProfile")).StatusCode == HttpStatusCode.Forbidden, "Customers cannot edit freelancer matching profiles");
        var profilePage = await Get(freelancer, "/Freelancers/MatchingProfile");
        var profileToken = WebUtility.HtmlDecode(Regex.Match(profilePage, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        using var savedProfile = await freelancer.PostAsync("/Freelancers/MatchingProfile", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = profileToken, ["Description"] = "SEO professional", ["Skills"] = "SEO, seo, Copywriting", ["Languages"] = "English", ["TimeZoneId"] = "UTC", ["Availability"] = "true", ["ExperienceLevel"] = "Expert", ["FreelancerId"] = target.ToString()
        }));
        check(savedProfile.StatusCode == HttpStatusCode.Redirect, "Freelancers can maintain their own professional matching data");
        var own = await db.FreelancerProfiles.AsNoTracking().Include(item => item.FreelancerSkills).SingleAsync(item => item.FreelancerId == 4);
        check(own.Description == "SEO professional" && own.FreelancerSkills.Count == 2 && own.TimeZoneId == "UTC", "Skills are deduplicated and overposted freelancer identity is ignored");
        check(!db.Database.HasPendingModelChanges(), "Recommendation migration snapshot matches the current model");
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261124144622_AddServiceImages");
        await migrator.MigrateAsync();
        check(await db.JobRequests.AnyAsync(item => item.JobRequestId == job.JobRequestId), "Recommendation migration rolls back and reapplies without deleting projects");
        job = (await db.JobRequests.AsNoTracking().SingleAsync(item => item.JobRequestId == job.JobRequestId));
        await db.JobRequests.Where(item => item.JobRequestId == job.JobRequestId).ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, JobRequestStatus.Closed));
        check((await customer.GetAsync(path)).StatusCode == HttpStatusCode.NotFound && (await Post(customer, "Results")).StatusCode == HttpStatusCode.NotFound, "Closed projects cannot generate new recommendations");
    }
}

internal sealed class UnavailableSemanticMatcher : ISemanticMatcher
{
    public Task<double[]?> MatchAsync(string project, IReadOnlyList<string> profiles, CancellationToken cancellationToken) => Task.FromResult<double[]?>(null);
}

internal sealed class FixedHttpClientFactory(HttpClient client) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => client;
}

internal sealed class EmbeddingHandler : HttpMessageHandler
{
    public string Mode { get; set; } = "success";
    public int Calls { get; private set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        if (Mode == "timeout") await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        if (Mode == "failure") return new(HttpStatusCode.ServiceUnavailable);
        if (Mode == "malformed") return new(HttpStatusCode.OK) { Content = new StringContent("not json") };
        using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var count = body.RootElement.GetProperty("input").GetArrayLength();
        if (Mode == "incomplete") count--;
        var data = Enumerable.Range(0, count).Reverse().Select(index => new { index, embedding = Mode == "zero" ? new[] { 0f, 0f } : index < 2 ? new[] { 1f, 0f } : new[] { 0f, 1f } }).ToArray();
        return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { data }), Encoding.UTF8, "application/json") };
    }
}
