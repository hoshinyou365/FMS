namespace FMS.Models;

public sealed class RecommendationOptions
{
    public bool EnableSemanticMatching { get; set; }
    public string ApiKey { get; set; } = "";
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";
    public int TimeoutSeconds { get; set; } = 10;
    public RecommendationWeights Weights { get; set; } = new();
}

public sealed class RecommendationWeights
{
    public double Relevance { get; set; } = 35;
    public double Skills { get; set; } = 25;
    public double Category { get; set; } = 10;
    public double Budget { get; set; } = 10;
    public double Delivery { get; set; } = 10;
    public double Experience { get; set; } = 5;
    public double Reputation { get; set; } = 5;

    public bool IsValid() => new[] { Relevance, Skills, Category, Budget, Delivery, Experience, Reputation }
        .All(weight => double.IsFinite(weight) && weight >= 0 && weight <= 1000) && Relevance + Skills > 0;
}

public sealed record FreelancerOffer(int? ServiceId, string Title, string Description, decimal Price, int DeliveryDays);
public sealed record PortfolioEvidence(string Title, string? Description);

// A deliberately restricted projection: no email, phone, birth date, gender, or account credentials.
public sealed class FreelancerCandidate
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public string? Summary { get; init; }
    public string? Experience { get; init; }
    public ExperienceLevel? ExperienceLevel { get; init; }
    public decimal? HourlyRate { get; init; }
    public bool Available { get; init; }
    public bool Active { get; init; }
    public string? Languages { get; init; }
    public string? TimeZoneId { get; init; }
    public IReadOnlyList<string> Skills { get; init; } = [];
    public IReadOnlyList<int> CategoryIds { get; init; } = [];
    public IReadOnlyList<FreelancerOffer> Offers { get; init; } = [];
    public IReadOnlyList<PortfolioEvidence> Portfolio { get; init; } = [];
    public int VerifiedReviewCount { get; set; }
    public double? VerifiedRating { get; set; }
    public int CompletedProjects { get; set; }
    public bool HasProposal { get; init; }
    public bool Invited { get; set; }
}

public sealed record FreelancerRecommendation(
    int FreelancerId, string Name, string Summary, int MatchScore,
    IReadOnlyList<string> MatchedSkills, string? RelevantExperience,
    IReadOnlyList<string> RelevantPortfolio, string BudgetCompatibility,
    string AvailabilityCompatibility, string Explanation, IReadOnlyList<string> Uncertainties,
    decimal? HourlyRate, double? VerifiedRating, int VerifiedReviewCount, int CompletedProjects,
    int? ServiceId, string? ServiceTitle, bool HasProposal, bool Invited);

public sealed record RecommendationResult(
    IReadOnlyList<FreelancerRecommendation> Freelancers,
    string MatchingMode, string Notice, int EligibleCount,
    IReadOnlyDictionary<string, int> Exclusions);

public sealed record RecommendationPage(int JobId, JobRequestFormModel Form);
