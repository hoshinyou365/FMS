
namespace FMS.Models;

public sealed class FreelancerDirectoryViewModel
{
    public string? Search { get; set; }

    public IReadOnlyList<FreelancerProfile> Freelancers { get; set; } = [];
    public IReadOnlyDictionary<int, FreelancerRatingSummary> Ratings { get; set; } =
        new Dictionary<int, FreelancerRatingSummary>();
}

public sealed record FreelancerRatingSummary(double Average, int Count);
