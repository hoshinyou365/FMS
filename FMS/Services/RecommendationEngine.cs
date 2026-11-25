using System.Text.RegularExpressions;
using FMS.Models;

namespace FMS.Services;

public static partial class RecommendationEngine
{
    private static readonly (string Phrase, string Canonical)[] Aliases =
    [
        ("search engine optimization", "seo"), ("search engine optimisation", "seo"),
        ("pay per click", "ppc"), ("pay-per-click", "ppc"),
        ("google adwords", "google ads"), ("facebook ads", "meta ads"),
        ("social media marketing", "smm"), ("user interface", "ui"),
        ("user experience", "ux"), ("javascript", "js"), ("typescript", "ts")
    ];
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    { "a", "an", "and", "are", "as", "at", "be", "by", "for", "from", "i", "in", "is", "it", "my", "of", "on", "or", "our", "the", "to", "we", "with", "you", "your", "need", "project", "looking", "freelancer" };

    public static string Normalize(string text)
    {
        text = text.ToLowerInvariant();
        foreach (var (phrase, canonical) in Aliases)
            text = Regex.Replace(text, @"(?<![\p{L}\p{N}])" + Regex.Escape(phrase) + @"(?![\p{L}\p{N}])", canonical);
        return Space().Replace(text.Trim(), " ");
    }

    private static HashSet<string> Tokens(string text) => Word().Matches(Normalize(text)).Select(match => match.Value)
        .Where(word => !StopWords.Contains(word)).ToHashSet(StringComparer.Ordinal);

    public static double TextSimilarity(string query, string document)
    {
        var left = Tokens(query); var right = Tokens(document);
        return left.Count == 0 || right.Count == 0 ? 0 : left.Intersect(right).Count() / Math.Sqrt(left.Count * (double)right.Count);
    }

    public static string ProjectText(JobRequestFormModel form) => $"{form.Title}\n{form.RequiredSkills}\n{form.Description}";

    public static string CandidateText(FreelancerCandidate candidate) => string.Join('\n',
        string.Join(", ", candidate.Skills), Truncate(candidate.Summary, 500), Truncate(candidate.Experience, 500),
        Truncate(string.Join('\n', candidate.Offers.Select(offer => $"{offer.Title}: {offer.Description}")), 800),
        Truncate(string.Join('\n', candidate.Portfolio.Select(item => $"{item.Title}: {item.Description}")), 400));

    public static string[] MatchedSkills(JobRequestFormModel form, FreelancerCandidate candidate) =>
        RecommendationCriteria.Split(form.RequiredSkills)
            .Where(skill => candidate.Skills.Any(known => Normalize(known) == Normalize(skill))).ToArray();

    public static string? Exclusion(JobRequestFormModel form, FreelancerCandidate candidate, DateTime today)
    {
        if (!candidate.Active) return "Inactive account";
        if (!candidate.Available) return "Not available for new work";
        if (form.CategoryId.HasValue && !candidate.CategoryIds.Contains(form.CategoryId.Value)) return "Service category";
        if (form.RequireAllSkills && MatchedSkills(form, candidate).Length != RecommendationCriteria.Split(form.RequiredSkills).Length)
            return "Required skills are not confirmed";
        if (RecommendationCriteria.Split(form.RequiredLanguages).Any(language =>
            !RecommendationCriteria.Split(candidate.Languages).Contains(language, StringComparer.OrdinalIgnoreCase)))
            return "Required languages are not confirmed";
        if (!string.IsNullOrWhiteSpace(form.RequiredTimeZoneId) && !SameTimeZone(form.RequiredTimeZoneId, candidate.TimeZoneId))
            return "Required time zone is not confirmed";
        if (form.DeadlineUtc?.Date < today.Date) return "Project deadline has passed";
        // The same offer must satisfy BOTH constraints; never combine one service's price with another's delivery.
        if ((form.StrictBudget || form.StrictDeadline) && !candidate.Offers.Any(offer =>
            (!form.StrictBudget || (form.Budget.HasValue && offer.Price <= form.Budget)) &&
            (!form.StrictDeadline || (form.DeadlineUtc.HasValue && today.Date.AddDays(offer.DeliveryDays) <= form.DeadlineUtc.Value.Date))))
            return "Confirmed budget and delivery requirements";
        return null;
    }

    private static bool SameTimeZone(string required, string? actual)
    {
        if (actual is null || !TimeZoneInfo.TryFindSystemTimeZoneById(required, out var left)
            || !TimeZoneInfo.TryFindSystemTimeZoneById(actual, out var right)) return false;
        return left.Id.Equals(right.Id, StringComparison.OrdinalIgnoreCase);
    }

    public static FreelancerRecommendation Rank(JobRequestFormModel form, FreelancerCandidate candidate,
        RecommendationWeights weights, DateTime today, double? semanticScore = null)
    {
        var projectText = ProjectText(form);
        var skills = RecommendationCriteria.Split(form.RequiredSkills);
        var matched = MatchedSkills(form, candidate);
        var relevance = semanticScore ?? TextSimilarity(projectText, CandidateText(candidate));
        var offer = candidate.Offers
            .Where(item => (!form.StrictBudget || item.Price <= form.Budget)
                && (!form.StrictDeadline || today.Date.AddDays(item.DeliveryDays) <= form.DeadlineUtc?.Date))
            .OrderByDescending(item => TextSimilarity(projectText, item.Title + " " + item.Description) * 2
                + BudgetScore(form, item) + DeliveryScore(form, item, today))
            .ThenBy(item => item.ServiceId).FirstOrDefault();
        var parts = new List<(double Score, double Weight)> { (relevance, weights.Relevance) };
        if (skills.Length > 0) parts.Add((matched.Length / (double)skills.Length, weights.Skills));
        if (form.CategoryId.HasValue) parts.Add((1, weights.Category)); // Eligibility already checked.
        if (form.Budget.HasValue) parts.Add((offer is null ? .5 : BudgetScore(form, offer), weights.Budget));
        if (form.DeadlineUtc.HasValue || form.ExpectedDays.HasValue)
            parts.Add((offer is null ? .5 : DeliveryScore(form, offer, today), weights.Delivery));
        if (form.PreferredExperienceLevel.HasValue)
            parts.Add((candidate.ExperienceLevel.HasValue
                ? Math.Min(1, (double)candidate.ExperienceLevel.Value / (double)form.PreferredExperienceLevel.Value) : .5, weights.Experience));
        // A neutral prior and a small, bounded history weight keep newcomers competitive.
        var rating = candidate.VerifiedRating.HasValue
            ? (candidate.VerifiedRating.Value / 5 * candidate.VerifiedReviewCount + .5 * 5) / (candidate.VerifiedReviewCount + 5) : .5;
        var history = candidate.CompletedProjects > 0 ? .5 + .5 * candidate.CompletedProjects / (candidate.CompletedProjects + 5d) : .5;
        parts.Add(((rating + history) / 2, weights.Reputation));
        var totalWeight = parts.Sum(part => part.Weight);
        var score = totalWeight > 0 ? (int)Math.Round(parts.Sum(part => part.Score * part.Weight) / totalWeight * 100) : 0;
        var gaps = new List<string>();
        if (skills.Length > matched.Length) gaps.Add("Skills not confirmed on the profile: " + string.Join(", ", skills.Except(matched)) + ".");
        if (!candidate.ExperienceLevel.HasValue && form.PreferredExperienceLevel.HasValue) gaps.Add("Experience level is not provided.");
        if (candidate.ExperienceLevel < form.PreferredExperienceLevel) gaps.Add("Self-reported experience level is below your preference.");
        if (candidate.VerifiedReviewCount == 0) gaps.Add("No verified customer reviews yet.");
        if (candidate.CompletedProjects == 0) gaps.Add("No completed projects are recorded yet.");
        if (string.IsNullOrWhiteSpace(candidate.Experience)) gaps.Add("Professional experience is not provided.");
        if (offer is null) gaps.Add("Project price and delivery need confirmation; hourly rates are not treated as project totals.");
        if (offer is not null && !candidate.HasProposal) gaps.Add("Published service price and delivery are indicative; request a project-specific proposal.");
        if (offer is not null && offer.DeliveryDays > form.ExpectedDays) gaps.Add("Published or proposed delivery exceeds your preferred duration.");
        var budgetText = !form.Budget.HasValue ? "No maximum budget specified."
            : offer is null ? "Budget fit unknown; request a project quote."
            : $"{(candidate.HasProposal ? "Proposal" : "Published service")}: {offer.Price:N2}; "
                + (offer.Price <= form.Budget ? (form.MinimumBudget.HasValue && offer.Price < form.MinimumBudget ? "below your preferred range." : "within your maximum budget.") : "above your maximum budget.");
        var availability = "Profile marked available for new work.";
        if (offer is not null)
        {
            availability += $" {(candidate.HasProposal ? "Proposed" : "Published")} delivery: {offer.DeliveryDays} day(s).";
            if (form.DeadlineUtc.HasValue) availability += today.Date.AddDays(offer.DeliveryDays) <= form.DeadlineUtc.Value.Date
                ? " Fits the deadline if work starts today." : " Exceeds the deadline if work starts today.";
            if (form.ExpectedDays.HasValue) availability += offer.DeliveryDays <= form.ExpectedDays ? " Within your preferred duration." : " Exceeds your preferred duration.";
        }
        else availability += " Delivery time is unknown.";
        var evidence = new List<string>();
        if (matched.Length > 0) evidence.Add("Listed skills match " + string.Join(", ", matched) + ".");
        if (form.CategoryId.HasValue) evidence.Add("Has an active service in your chosen category.");
        if (offer is not null) evidence.Add($"{(candidate.HasProposal ? "Submitted proposal" : "Relevant published service")}: {offer.Title}.");
        if (candidate.ExperienceLevel.HasValue) evidence.Add($"Self-reported experience level: {candidate.ExperienceLevel}.");
        if (evidence.Count == 0) evidence.Add("Ranked using the available professional profile text; review the profile to confirm suitability.");
        return new(candidate.Id, candidate.Name, Truncate(candidate.Summary, 300) ?? "No professional summary provided.",
            Math.Clamp(score, 0, 100), matched, Truncate(candidate.Experience, 350),
            candidate.Portfolio.OrderByDescending(item => TextSimilarity(projectText, item.Title + " " + item.Description))
                .Take(2).Select(item => item.Title).ToArray(), budgetText, availability, string.Join(" ", evidence), gaps,
            candidate.HourlyRate, candidate.VerifiedRating, candidate.VerifiedReviewCount, candidate.CompletedProjects,
            offer?.ServiceId, offer?.Title, candidate.HasProposal, candidate.Invited);
    }

    private static double BudgetScore(JobRequestFormModel form, FreelancerOffer offer) => !form.Budget.HasValue ? .5
        : offer.Price <= form.Budget ? (offer.Price < form.MinimumBudget ? .9 : 1) : (double)form.Budget.Value / (double)Math.Max(offer.Price, 1);
    private static double DeliveryScore(JobRequestFormModel form, FreelancerOffer offer, DateTime today)
    {
        var days = new List<double>();
        if (form.ExpectedDays.HasValue) days.Add(form.ExpectedDays.Value);
        if (form.DeadlineUtc.HasValue) days.Add(Math.Max(0, (form.DeadlineUtc.Value.Date - today.Date).TotalDays));
        return days.Count == 0 ? .5 : Math.Min(1, days.Min() / Math.Max(offer.DeliveryDays, 1));
    }
    private static string? Truncate(string? text, int limit) => text is null || text.Length <= limit ? text : text[..limit] + "…";
    [GeneratedRegex(@"\s+")] private static partial Regex Space();
    [GeneratedRegex(@"[\p{L}\p{N}+#.]+") ] private static partial Regex Word();
}
