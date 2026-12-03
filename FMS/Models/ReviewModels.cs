using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.WebUtilities;

namespace FMS.Models;

public sealed class ReviewInput
{
    [Required(ErrorMessage = "Choose a star rating."), Range(1, 5, ErrorMessage = "Choose between 1 and 5 stars.")]
    public int? Rating { get; set; }
    [StringLength(120)]
    public string? Title { get; set; }
    [StringLength(2000)]
    public string? Comment { get; set; }
    public string RowVersion { get; set; } = "";
}

public sealed class ModerationInput
{
    public bool Hide { get; set; }
    [Required, StringLength(500, MinimumLength = 5)]
    public string Reason { get; set; } = "";
    [Required]
    public string RowVersion { get; set; } = "";
}

public sealed class ReviewFilter
{
    public string? Search { get; set; }
    public int? Rating { get; set; }
    public string Sort { get; set; } = "newest";
    public string Visibility { get; set; } = "all";
    public int Page { get; set; } = 1;
    public void Normalize()
    {
        Search = Search?.Trim();
        if (Search?.Length > 200) Search = Search[..200];
        if (Rating is < 1 or > 5) Rating = null;
        Sort = Sort == "highest" ? "highest" : "newest";
        Visibility = Visibility is "hidden" or "visible" ? Visibility : "all";
    }
}

public sealed class ReviewPage
{
    public ReviewFilter Filter { get; set; } = new();
    public string Path { get; set; } = "/Reviews";
    public bool CustomerActions { get; set; }
    public bool AdminActions { get; set; }
    public int CurrentUserId { get; set; }
    public int Total { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / 10d));
    public int PublicCount { get; set; }
    public double? Average { get; set; }
    public Dictionary<int, int> Distribution { get; set; } = [];
    public IReadOnlyList<Review> Reviews { get; set; } = [];
    public OwnReviewRating? OwnReview { get; set; }
    public string? WriteReviewUrl { get; set; }
    public bool HasFilters => Filter.Rating.HasValue || !string.IsNullOrEmpty(Filter.Search)
        || (AdminActions && Filter.Visibility != "all");

    public string PageUrl(int page) => ResultsUrl(page, Filter.Rating);
    public string RatingUrl(int? rating) => ResultsUrl(1, rating);

    private string ResultsUrl(int page, int? rating) => QueryHelpers.AddQueryString(Path, new Dictionary<string, string?>
    {
        ["search"] = Filter.Search, ["rating"] = rating?.ToString(),
        ["sort"] = Filter.Sort, ["visibility"] = AdminActions ? Filter.Visibility : null, ["page"] = page.ToString()
    }) + "#review-results";
}

public sealed record OwnReviewRating(int ReviewId, int Rating, bool IsHidden, int? JobRequestId);

public sealed class ReviewFormPage
{
    public int? Id { get; set; }
    public required OrderItem Item { get; set; }
    public ReviewInput Form { get; set; } = new();
}

public sealed class ProjectReviewFormPage
{
    public required JobRequest Job { get; set; }
    public int? Id { get; set; }
    public bool IsFreelancerReview { get; set; }
    public ReviewInput Form { get; set; } = new();
}

public sealed class ReviewModerationPage
{
    public required Review Review { get; set; }
    public ModerationInput Form { get; set; } = new();
}

public sealed class EligibleReviewPage
{
    public IReadOnlyList<Order> Orders { get; set; } = [];
    public IReadOnlyList<JobRequest> Projects { get; set; } = [];
    public int Page { get; set; }
    public int Pages { get; set; }
    public int CustomerId { get; set; }
    public bool IsFreelancer { get; set; }
}

public sealed class FreelancerDetailsPage
{
    public required FreelancerProfile Profile { get; set; }
    public ReviewPage Reviews { get; set; } = new();
    public IReadOnlyList<Service> Services { get; set; } = [];
}
