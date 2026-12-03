namespace FMS.Services;

public static class StepWorkflow
{
    public static bool CanUpdate(JobRequest job, ProjectMilestone step) =>
        job.HiredFreelancerId.HasValue && job.Status != JobRequestStatus.Cancelled
        && !job.FinalSubmittedAtUtc.HasValue && !job.ProjectApprovedAtUtc.HasValue
        && step.Status is MilestoneStatus.Pending or MilestoneStatus.InProgress or MilestoneStatus.RevisionRequested;

    public static bool CanReview(JobRequest job, ProjectMilestone step) =>
        job.HiredFreelancerId.HasValue && job.Status != JobRequestStatus.Cancelled
        && !job.ProjectApprovedAtUtc.HasValue && step.Status == MilestoneStatus.Completed;

    // Check the version seen by the actor even when a later submission has the same status.
    public static bool IsCurrent(ProjectMilestone step, long version) => step.UpdatedAtUtc.Ticks == version;

    public static ProjectUpdate Record(JobRequest job, ProjectMilestone step, int authorId, long version, MilestoneStatus status, string note)
    {
        var eligible = status switch
        {
            MilestoneStatus.Completed or MilestoneStatus.InProgress => job.HiredFreelancerId == authorId && CanUpdate(job, step),
            MilestoneStatus.RevisionRequested or MilestoneStatus.Approved => job.CustomerId == authorId && CanReview(job, step),
            _ => false
        };
        if (!eligible || !IsCurrent(step, version))
            throw new InvalidOperationException("This submission changed. Review the latest step before continuing.");
        step.Status = status;
        step.UpdatedAtUtc = new DateTime(Math.Max(DateTime.UtcNow.Ticks, step.UpdatedAtUtc.Ticks + 1), DateTimeKind.Utc);
        if (status == MilestoneStatus.RevisionRequested)
            job.FinalSubmittedAtUtc = null;
        if (status is MilestoneStatus.InProgress or MilestoneStatus.Completed)
            step.ProgressUpdate = note;
        return new ProjectUpdate
        {
            JobRequestId = job.JobRequestId, ProjectMilestoneId = step.ProjectMilestoneId,
            AuthorUserId = authorId, Content = note, CreatedAtUtc = step.UpdatedAtUtc,
            Kind = status switch
            {
                MilestoneStatus.Completed => ProjectUpdateKind.MilestoneSubmitted,
                MilestoneStatus.RevisionRequested => ProjectUpdateKind.RevisionRequested,
                MilestoneStatus.Approved => ProjectUpdateKind.MilestoneApproved,
                _ => ProjectUpdateKind.General
            }
        };
    }
}
