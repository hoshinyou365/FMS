using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public static class ProjectContractWorkflow
{
    public static ProjectContract CreateInitial(
        JobRequest job,
        JobProposal proposal,
        string clientName,
        string clientEmail,
        string freelancerName,
        string freelancerEmail,
        IEnumerable<ProjectMilestone> milestones,
        int createdByUserId)
    {
        var startDate = job.HiredAtUtc ?? DateTime.UtcNow;
        var expectedCompletionDate = startDate.AddDays(proposal.EstimatedDays);
        var requirements = new List<string>();
        if (!string.IsNullOrWhiteSpace(job.RequiredSkills))
            requirements.Add($"Required skills: {job.RequiredSkills}");
        if (!string.IsNullOrWhiteSpace(job.RequiredLanguages))
            requirements.Add($"Required languages: {job.RequiredLanguages}");
        if (!string.IsNullOrWhiteSpace(job.RequiredTimeZoneId))
            requirements.Add($"Required time zone: {job.RequiredTimeZoneId}");
        if (job.ExpectedDays.HasValue)
            requirements.Add($"Expected duration: {job.ExpectedDays.Value} day(s)");
        if (job.RequireAllSkills)
            requirements.Add("All listed skills are required.");
        if (job.StrictBudget)
            requirements.Add("The project budget is strict.");
        if (job.StrictDeadline)
            requirements.Add("The project deadline is strict.");

        var milestoneList = milestones.ToList();

        return new ProjectContract
        {
            JobRequestId = job.JobRequestId,
            JobProposalId = proposal.JobProposalId,
            ClientId = job.CustomerId,
            FreelancerId = proposal.FreelancerId,
            Version = 1,
            ClientFullName = clientName,
            ClientEmail = clientEmail,
            FreelancerFullName = freelancerName,
            FreelancerEmail = freelancerEmail,
            ProjectTitle = job.Title,
            ProjectDescription = job.Description,
            ScopeOfWork = job.Description,
            ExpectedDeliverables = BuildDeliverables(milestoneList),
            Requirements = requirements.Count == 0
                ? "No additional structured requirements were provided."
                : string.Join(Environment.NewLine, requirements),
            FreelancerProposal = proposal.CoverLetter,
            AgreedAmount = proposal.BidAmount,
            PaymentMethod = "Selected by the client when recording a project payment in FMS.",
            PaymentTerms = "The agreed amount is the accepted proposal price. Project payments are recorded off-platform and remain pending until verified by an FMS administrator. The existing workflow requires verified payment before work approval.",
            PaymentSchedule = BuildPaymentSchedule(job.PaymentPlan, milestoneList, proposal.BidAmount),
            StartDateUtc = startDate,
            ExpectedCompletionDateUtc = expectedCompletionDate,
            DeadlineUtc = job.DeadlineUtc ?? expectedCompletionDate,
            ClientResponsibilities = "Provide clear project requirements; provide necessary materials and information; make payments according to the agreed terms; and review submitted work and provide feedback.",
            FreelancerResponsibilities = $"Complete the work according to the agreed requirements; deliver by the agreed deadline; maintain communication with the client; and make revisions according to the agreed revision terms. The accepted proposal estimated {proposal.EstimatedDays} day(s) for delivery.",
            TermsAndConditions = "Both parties must follow the agreed project requirements. Any scope changes must be documented as a new contract version and accepted by both parties. Both parties must follow the agreed payment terms and deadlines. Under the existing FMS workflow, a customer may cancel only when no project payment record exists. Disputes may be raised with FMS support for administrator investigation; FMS does not specify an external dispute forum.",
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = DateTime.UtcNow,
            ContractStatus = ProjectContractStatus.PendingAcceptance
        };
    }

    public static ProjectContract CreateRevision(
        ProjectContract current,
        int newVersion,
        int createdByUserId,
        string addendum)
    {
        return new ProjectContract
        {
            JobRequestId = current.JobRequestId,
            JobProposalId = current.JobProposalId,
            ClientId = current.ClientId,
            FreelancerId = current.FreelancerId,
            Version = newVersion,
            ParentContractId = current.ProjectContractId,
            ClientFullName = current.ClientFullName,
            ClientEmail = current.ClientEmail,
            FreelancerFullName = current.FreelancerFullName,
            FreelancerEmail = current.FreelancerEmail,
            ProjectTitle = current.ProjectTitle,
            ProjectDescription = current.ProjectDescription,
            ScopeOfWork = current.ScopeOfWork,
            ExpectedDeliverables = current.ExpectedDeliverables,
            Requirements = current.Requirements,
            FreelancerProposal = current.FreelancerProposal,
            AgreedAmount = current.AgreedAmount,
            PaymentMethod = current.PaymentMethod,
            PaymentTerms = current.PaymentTerms,
            PaymentSchedule = current.PaymentSchedule,
            StartDateUtc = current.StartDateUtc,
            ExpectedCompletionDateUtc = current.ExpectedCompletionDateUtc,
            DeadlineUtc = current.DeadlineUtc,
            ClientResponsibilities = current.ClientResponsibilities,
            FreelancerResponsibilities = current.FreelancerResponsibilities,
            TermsAndConditions = current.TermsAndConditions,
            Addendum = addendum,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = DateTime.UtcNow,
            ContractStatus = ProjectContractStatus.PendingAcceptance
        };
    }

    public static async Task<ProjectContract?> CreateAmendmentAsync(
        DB db,
        int jobRequestId,
        int createdByUserId,
        string addendum,
        string? paymentMethod = null,
        string? paymentSchedule = null,
        CancellationToken token = default)
    {
        var current = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .FirstOrDefaultAsync(token);
        if (current is null)
            return null;
        if (current.ContractStatus != ProjectContractStatus.Active)
            throw new InvalidOperationException("A new contract amendment requires the current version to be active.");

        var job = await db.JobRequests.AsNoTracking()
            .Where(item => item.JobRequestId == jobRequestId)
            .Select(item => new { item.PaymentPlan })
            .SingleAsync(token);
        var milestones = await db.ProjectMilestones.AsNoTracking()
            .Where(milestone => milestone.JobRequestId == jobRequestId)
            .OrderBy(milestone => milestone.DueDateUtc)
            .ThenBy(milestone => milestone.CreatedAtUtc)
            .ToListAsync(token);
        var jobDetails = await db.JobDetails.AsNoTracking()
            .Where(details => details.JobRequestId == jobRequestId)
            .Include(details => details.ReferenceFiles)
                .ThenInclude(reference => reference.PrivateFile)
            .SingleOrDefaultAsync(token);
        var revised = CreateRevision(
            current,
            current.Version + 1,
            createdByUserId,
            addendum);
        if (jobDetails is null)
            revised.ExpectedDeliverables = BuildDeliverables(milestones);
        else
            ApplyJobDetailsSnapshot(revised, jobDetails);
        revised.PaymentSchedule = paymentSchedule
            ?? BuildPaymentSchedule(job.PaymentPlan, milestones, current.AgreedAmount);
        if (paymentMethod is not null)
            revised.PaymentMethod = paymentMethod;

        db.ProjectContracts.Add(revised);
        return revised;
    }

    public static async Task<ProjectContract> CreateJobDetailsAmendmentAsync(
        DB db,
        JobDetails details,
        int createdByUserId,
        CancellationToken token = default)
    {
        var current = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == details.JobRequestId)
            .OrderByDescending(contract => contract.Version)
            .FirstOrDefaultAsync(token);
        if (current is null || current.ContractStatus != ProjectContractStatus.Active)
            throw new InvalidOperationException("Job details can only amend an active contract.");

        var nextVersion = current.Version + 1;
        var revised = CreateRevision(
            current,
            nextVersion,
            createdByUserId,
            "The Job Details were created or updated. Review the revised project instructions above.");
        ApplyJobDetailsSnapshot(revised, details);
        db.ProjectContracts.Add(revised);
        return revised;
    }

    private static void ApplyJobDetailsSnapshot(ProjectContract contract, JobDetails details)
    {
        contract.ProjectTitle = details.JobTitle;
        contract.ProjectDescription = details.Description;
        contract.ScopeOfWork = details.Description;
        contract.Requirements = details.Requirements;
        contract.ExpectedDeliverables = details.Deliverables;
        contract.DeadlineUtc = details.DeadlineUtc ?? contract.DeadlineUtc;
        var referenceFiles = details.ReferenceFiles
            .Select(reference => reference.PrivateFile?.OriginalFileName)
            .Where(fileName => !string.IsNullOrWhiteSpace(fileName))
            .ToArray();
        if (referenceFiles.Length > 0)
            contract.Addendum = $"Job details were revised. Reference files: {string.Join(", ", referenceFiles)}";
    }

    public static string BuildPaymentSchedule(
        ProjectPaymentPlan? plan,
        IEnumerable<ProjectMilestone> milestones,
        decimal agreedAmount)
    {
        var activeMilestones = milestones
            .Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
            .OrderBy(milestone => milestone.DueDateUtc)
            .ThenBy(milestone => milestone.CreatedAtUtc)
            .ToList();
        if (plan == ProjectPaymentPlan.FullProject)
            return $"Full-project payment: {agreedAmount:C}.";

        var milestoneSchedule = activeMilestones.Count == 0
            ? "No active milestones are currently recorded."
            : string.Join(Environment.NewLine, activeMilestones.Select(milestone =>
                $"{milestone.Title}: {milestone.PaymentAmount?.ToString("C") ?? "amount not set"}" +
                (milestone.DueDateUtc.HasValue ? $", due {milestone.DueDateUtc.Value:yyyy-MM-dd}" : "")));

        return plan == ProjectPaymentPlan.PerMilestone
            ? $"Per-milestone payments (agreed total {agreedAmount:C}):{Environment.NewLine}{milestoneSchedule}"
            : $"The payment plan is selected by the client in FMS before the first payment: full-project or per-milestone. Agreed total: {agreedAmount:C}.{Environment.NewLine}{milestoneSchedule}";
    }

    private static string BuildDeliverables(IEnumerable<ProjectMilestone> milestones)
    {
        var deliverables = milestones
            .Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
            .OrderBy(milestone => milestone.DueDateUtc)
            .ThenBy(milestone => milestone.CreatedAtUtc)
            .Select(milestone =>
                $"{milestone.Title}: {milestone.Description ?? "No additional description."}" +
                (milestone.DueDateUtc.HasValue ? $" Due {milestone.DueDateUtc.Value:yyyy-MM-dd}." : ""))
            .ToArray();
        return deliverables.Length == 0
            ? "No milestone deliverables were recorded at contract creation. The parties should define them in the project workspace."
            : string.Join(Environment.NewLine, deliverables);
    }

    public static async Task<bool> IsProjectReadyAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var latestStatus = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => (ProjectContractStatus?)contract.ContractStatus)
            .FirstOrDefaultAsync(token);

        // Projects accepted before contracts were introduced retain their existing workflow.
        return latestStatus is null || latestStatus == ProjectContractStatus.Active;
    }

    public static async Task<bool> CanViewPaymentsAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var latestStatus = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => (ProjectContractStatus?)contract.ContractStatus)
            .FirstOrDefaultAsync(token);

        return latestStatus is null
            || latestStatus is ProjectContractStatus.Active or ProjectContractStatus.Completed;
    }

    public static async Task MarkCompletedIfNeededAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        if (!await ProjectCompletion.IsCompleteAsync(db, jobRequestId, token))
            return;

        var latest = await db.ProjectContracts
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .FirstOrDefaultAsync(token);
        if (latest?.ContractStatus == ProjectContractStatus.Active)
        {
            latest.ContractStatus = ProjectContractStatus.Completed;
            await db.SaveChangesAsync(token);
        }
    }

    public static async Task MarkCancelledAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var latest = await db.ProjectContracts
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .FirstOrDefaultAsync(token);
        if (latest is not null && latest.ContractStatus is not (ProjectContractStatus.Cancelled or ProjectContractStatus.Completed))
        {
            latest.ContractStatus = ProjectContractStatus.Cancelled;
            await db.SaveChangesAsync(token);
        }
    }
}
