namespace FMS.Models;

public sealed class HomePageViewModel
{
    public IReadOnlyList<Service> Services { get; init; } = [];
    public IReadOnlyList<JobRequest> OpenJobs { get; init; } = [];
}
