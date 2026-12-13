using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public sealed record WorkspaceTask(string Title, string Status, string Message, string Label, string Url, bool YourTurn);

public sealed record StepSummary(int Id, string Title, MilestoneStatus Status, PaymentStatus? Payment = null);

// Only fields needed to choose a destination are read for the dashboard and job board.
public sealed class ProjectTaskState
{
    public int Id { get; init; }
    public required string Title { get; init; }
    public JobRequestStatus Status { get; init; }
    public int? HiredId { get; init; }
    public bool HasProposals { get; init; }
    public JobApplicationStatus? MyProposal { get; init; }
    public int? ContractId { get; init; }
    public ProjectContractStatus? ContractStatus { get; init; }
    public bool Accepted { get; init; }
    public bool RequestedRevision { get; init; }
    public bool FinalSubmitted { get; init; }
    public bool Approved { get; init; }
    public bool Reviewed { get; init; }
    public int? LegacyProgress { get; init; }
    public List<StepSummary> Steps { get; init; } = [];

    public WorkspaceTask Next(bool customer, int userId)
    {
        var details = $"/Jobs/Details/{Id}";
        var workspace = $"/Jobs/Workspace/{Id}";
        var other = customer ? "freelancer" : "client";
        WorkspaceTask Task(string status, string message, string label, string url, bool yourTurn = false) =>
            new(Title, status, message, label, url, yourTurn);

        if (Status == JobRequestStatus.Cancelled)
            return Task("Cancelled", "This project is closed.", "View job details", details);
        if (HiredId is null || !customer && HiredId != userId)
        {
            if (customer && Status == JobRequestStatus.Open && HasProposals)
                return Task("Proposals received", "Compare fees, delivery times and introductions before hiring.", "Compare proposals", details + "#proposals", true);
            if (customer && Status == JobRequestStatus.Open)
                return Task("Open for proposals", "Waiting for freelancers to send proposals.", "View job brief", details);
            if (!customer && MyProposal.HasValue)
                return Task(MyProposal.Value.ToString(), MyProposal == JobApplicationStatus.Pending && Status == JobRequestStatus.Open
                    ? "Waiting for the client to choose a proposal. You can still edit or withdraw yours."
                    : "You can view your proposal and the job brief.", "View your proposal", details + "#proposal");
            if (!customer && Status == JobRequestStatus.Open)
                return Task("Open for proposals", "Review the brief and send the client your fee and delivery estimate.", "Submit proposal", details + "#proposal", true);
            return Task("Closed to proposals", "The client has closed this job to new proposals.", "View job details", details);
        }

        if (ContractStatus == ProjectContractStatus.Cancelled)
            return Task("Contract cancelled", "The agreement is closed.", "View project", workspace);
        if (Approved || ContractStatus == ProjectContractStatus.Completed)
        {
            if (!customer)
                return Task("Completed", "The client approved the project.", "View project", workspace);

            return Reviewed ? Task("Completed", "Your project review is recorded.", "View project", workspace)
                : Task("Completed", "Share feedback about the freelancer.", "Review freelancer", $"/Reviews/CreateProject?jobRequestId={Id}", true);
        }
        if (ContractId.HasValue && ContractStatus != ProjectContractStatus.Active)
        {
            var revision = ContractStatus == ProjectContractStatus.RevisionRequested;
            var waiting = revision ? RequestedRevision : Accepted;
            var message = revision
                ? waiting ? $"Waiting for the {other} to revise the contract." : "Read the requested changes and prepare a revised contract."
                : waiting ? $"Waiting for the {other} to accept this version." : "Read the terms and accept this version or request changes.";
            return Task(revision ? "Contract changes requested" : "Awaiting contract acceptance", message, "Review contract", $"/Contracts/Details/{ContractId}", !waiting);
        }

        var submissions = Steps.Where(s => s.Status == MilestoneStatus.Completed).ToList();
        var submitted = submissions.FirstOrDefault(s => s.Payment != PaymentStatus.Pending) ?? submissions.FirstOrDefault();
        var work = Steps.FirstOrDefault(s => s.Status == MilestoneStatus.RevisionRequested)
            ?? Steps.FirstOrDefault(s => s.Status is MilestoneStatus.InProgress or MilestoneStatus.Pending);
        var allStepsApproved = Steps.Count > 0 && Steps.All(step => step.Status == MilestoneStatus.Approved);

        if (allStepsApproved)
        {
            return customer
                ? Task("Ready to finish", "Every active job step has been approved. Confirm that the project is done to move verified earnings to administrator payout processing.",
                    "Mark project done", workspace + "#completion", true)
                : Task("Waiting for client confirmation", "The client approved every job step. The client must mark the project as done before administrator payout processing can begin.",
                    "View project", workspace + "#completion");
        }

        if (submitted != null && customer)
        {
            if (submitted.Payment == PaymentStatus.Pending)
                return Task("Awaiting payment verification", $"An administrator is checking payment for {submitted.Title}. You can still review the workspace.",
                    "View submissions", workspace + "#job-steps-title");
            return Task("Awaiting client review", submitted.Title, "Review submitted steps", workspace + "#job-steps-title", true);
        }

        if (work != null)
        {
            var revision = work.Status == MilestoneStatus.RevisionRequested;
            return Task(revision ? "Revision requested" : "Work in progress",
                customer ? $"Waiting for the freelancer to update {work.Title}." : work.Title,
                customer ? "View step" : revision ? "Revise submission" : "Update progress", $"/Jobs/Step/{work.Id}", !customer);
        }

        if (submitted != null && !customer)
            return Task("Awaiting client approval", "Your submitted steps are waiting for the client to review and approve. You do not need to submit the whole project again.",
                "View project", workspace + "#job-steps-title");

        if (FinalSubmitted)
            return Task("Final project submitted", customer ? "Review the final project and approve completion." : "Waiting for the client to approve completion.",
                customer ? "Review completion" : "View final submission", workspace + "#completion", customer);

        if (Steps.Count > 0)
            return customer
                ? Task("Waiting for freelancer", "The freelancer has not submitted any steps for review yet.", "View workspace", workspace + "#job-steps-title")
                : Task("Work in progress", "Complete each job step and submit its evidence. The client will approve submitted steps in the workspace.",
                    "Continue work", workspace + "#job-steps-title", true);

        if (LegacyProgress == 100)
            return Task("Ready for final submission", customer ? "Waiting for the freelancer to submit the final project." : "Submit the finished project for client review.",
                customer ? "View workspace" : "Submit final project", workspace + "#completion", !customer);

        return Task("Awaiting job steps", customer ? "Add a step so the freelancer can submit work." : "Waiting for the client to add a job step.",
            customer ? "Manage job steps" : "View workspace", workspace + "#job-steps-title", customer);
    }
}

public static class ProjectTasks
{
    public static async Task<Dictionary<int, WorkspaceTask>> ForAsync(DB db, IQueryable<JobRequest> jobs, bool customer, int userId)
    {
        var rows = await Summaries(db, jobs, customer, userId).ToListAsync();
        return rows.ToDictionary(row => row.Id, row => row.Next(customer, userId));
    }

    public static IQueryable<ProjectTaskState> Summaries(DB db, IQueryable<JobRequest> jobs, bool customer, int userId) =>
        from job in jobs.AsNoTracking()
            let contract = job.Contracts.OrderByDescending(c => c.Version).FirstOrDefault()
            select new ProjectTaskState
            {
                Id = job.JobRequestId, Title = job.Title, Status = job.Status, HiredId = job.HiredFreelancerId,
                HasProposals = job.Proposals.Any(p => p.Status == JobApplicationStatus.Pending),
                MyProposal = job.Proposals.Where(p => p.FreelancerId == userId).Select(p => (JobApplicationStatus?)p.Status).FirstOrDefault(),
                ContractId = contract == null ? null : contract.ProjectContractId,
                ContractStatus = contract == null ? null : contract.ContractStatus,
                Accepted = contract != null && (customer ? contract.ClientAcceptedAtUtc.HasValue : contract.FreelancerAcceptedAtUtc.HasValue),
                RequestedRevision = contract != null && contract.RevisionRequestedById == userId,
                FinalSubmitted = job.FinalSubmittedAtUtc.HasValue, Approved = job.ProjectApprovedAtUtc.HasValue,
                Reviewed = customer && db.Reviews.Any(r => r.JobRequestId == job.JobRequestId && r.AuthorUserId == userId),
                LegacyProgress = db.ProgressUpdates.Where(u => u.JobDetails.JobRequestId == job.JobRequestId && u.Status == ProgressUpdateStatus.Submitted)
                    .OrderByDescending(u => u.SubmittedAtUtc).Select(u => (int?)u.ProgressPercentage).FirstOrDefault(),
                Steps = job.Milestones.Where(s => s.Status != MilestoneStatus.Cancelled)
                    .OrderBy(s => s.SortOrder).ThenBy(s => s.ProjectMilestoneId)
                    .Select(s => new StepSummary(s.ProjectMilestoneId, s.Title, s.Status,
                        job.ProjectPayments.Where(p => job.PaymentPlan == ProjectPaymentPlan.FullProject && p.ProjectMilestoneId == null
                            || job.PaymentPlan == ProjectPaymentPlan.PerMilestone && p.ProjectMilestoneId == s.ProjectMilestoneId)
                            .Select(p => (PaymentStatus?)p.PaymentStatus).FirstOrDefault())).ToList()
            };

    public static string StepStatus(this MilestoneStatus status) => status switch
    {
        MilestoneStatus.Pending => "Awaiting freelancer",
        MilestoneStatus.InProgress => "Work in progress",
        MilestoneStatus.Completed => "Awaiting client review",
        MilestoneStatus.RevisionRequested => "Revision requested",
        _ => status.ToString()
    };
}
