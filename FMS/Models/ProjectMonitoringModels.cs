namespace FMS.Models;

public sealed class AdminProjectDetailsViewModel
{
    public required JobRequest Job { get; set; }
    public IReadOnlyList<JobProposal> Applications { get; set; } = [];
    public IReadOnlyList<ProjectMilestone> Milestones { get; set; } = [];
    public IReadOnlyList<ProjectPayment> Payments { get; set; } = [];
    public IReadOnlyList<ProjectUpdate> Updates { get; set; } = [];
    public IReadOnlyList<ProjectSubmission> Submissions { get; set; } = [];
    public JobDetails? JobDetails { get; set; }
    public IReadOnlyList<ProgressUpdate> ProgressUpdates { get; set; } = [];
}
