
namespace FMS.Models;

public sealed class FreelancerDirectoryViewModel
{
    public string? Search { get; set; }

    public IReadOnlyList<FreelancerProfile> Freelancers { get; set; } = [];
}
