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
        var startDate = job.StartDateUtc ?? job.HiredAtUtc ?? DateTime.UtcNow;
        var agreedDurationDays = job.ExpectedDays ?? proposal.EstimatedDays;
        var expectedCompletionDate = startDate.AddDays(agreedDurationDays);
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
        // Full-project payment is the default for a new contract unless a per-milestone
        // plan was explicitly selected for the job.
        job.PaymentPlan ??= ProjectPaymentPlan.FullProject;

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
            PaymentMethod = "PayPal or DuitNow QR (customer chooses the preferred method).",
            PaymentTerms = "After both parties accept this contract, the client may pay the agreed full-project amount using PayPal or the FMS Admin DuitNow QR. PayPal payment confirmation usually takes around 2–3 minutes, subject to PayPal availability and review. For DuitNow QR, the client must upload the transaction reference and payment evidence; an FMS administrator must verify the actual bank transaction before the workspace is unlocked, so processing may take longer. FMS records the configured platform commission (8% by default). After the client approves the completed work, an FMS administrator selects the freelancer payout method: PayPal or manual DuitNow QR. PayPal eligibility, account reviews, balances, fees and country restrictions may apply. FMS is not an escrow service.",
            PaymentSchedule = BuildPaymentSchedule(job.PaymentPlan, milestoneList, proposal.BidAmount),
            StartDateUtc = startDate,
            ExpectedCompletionDateUtc = expectedCompletionDate,
            DeadlineUtc = job.DeadlineUtc ?? expectedCompletionDate,
            ClientResponsibilities = "Provide clear project requirements; provide necessary materials and information; make payments according to the agreed terms; and review submitted work and provide feedback.",
            FreelancerResponsibilities = $"Complete the work according to the agreed requirements; deliver by the agreed deadline; maintain communication with the client; and make revisions according to the agreed revision terms. The accepted proposal estimated {proposal.EstimatedDays} day(s) for delivery.",
            TermsAndConditions = "Both parties must follow the agreed project requirements. Any scope changes must be documented as a new contract version and accepted by both parties. The client must complete payment after contract acceptance and before project workspace access is enabled. For DuitNow QR, uploading transaction evidence is mandatory and the payment remains pending until an administrator verifies the actual bank transaction. FMS records its configured platform commission (8% by default). The freelancer's net earnings are paid only after the customer approves the final submission; the FMS administrator selects PayPal or manual DuitNow QR for the payout. PayPal processing, eligibility, account holds, fees and recipient country restrictions may apply. FMS is not an escrow service. Disputes may be raised with FMS support for administrator investigation; FMS does not specify an external dispute forum.",
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = DateTime.UtcNow,
            ContractStatus = ProjectContractStatus.PendingAcceptance
        };
    }

    public static ProjectContract CreateRevision(
        ProjectContract current,
        int newVersion,
        int createdByUserId,
        string addendum,
        ProjectContractRevisionForm? changes = null)
    {
        var now = DateTime.UtcNow;
        var isClient = createdByUserId == current.ClientId;
        var revisedDeadline = changes?.DeadlineUtc?.Date ?? current.DeadlineUtc;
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
            ScopeOfWork = string.IsNullOrWhiteSpace(changes?.ScopeOfWork) ? current.ScopeOfWork : changes.ScopeOfWork.Trim(),
            ExpectedDeliverables = string.IsNullOrWhiteSpace(changes?.ExpectedDeliverables) ? current.ExpectedDeliverables : changes.ExpectedDeliverables.Trim(),
            Requirements = string.IsNullOrWhiteSpace(changes?.Requirements) ? current.Requirements : changes.Requirements.Trim(),
            FreelancerProposal = current.FreelancerProposal,
            AgreedAmount = changes?.AgreedAmount ?? current.AgreedAmount,
            PaymentMethod = current.PaymentMethod,
            PaymentTerms = "The client pays the agreed full-project amount through PayPal or FMS Admin DuitNow QR after both parties accept the contract. DuitNow payments require a transaction reference and receipt upload, and are not confirmed until an administrator verifies the incoming bank transaction. FMS records its configured platform commission (8% by default). After the client approves the final submission, the administrator selects PayPal or manual DuitNow QR for the freelancer payout. Any change to an amount already paid must be reviewed and reconciled before payout.",
            PaymentSchedule = changes?.AgreedAmount.HasValue == true && changes.AgreedAmount.Value != current.AgreedAmount
                ? $"Revised agreed total: RM {changes.AgreedAmount.Value:0.00}. Both parties must agree the payment timing before recording payments."
                : current.PaymentSchedule,
            StartDateUtc = current.StartDateUtc,
            ExpectedCompletionDateUtc = revisedDeadline,
            DeadlineUtc = revisedDeadline,
            ClientResponsibilities = string.IsNullOrWhiteSpace(changes?.ClientResponsibilities) ? current.ClientResponsibilities : changes.ClientResponsibilities.Trim(),
            FreelancerResponsibilities = string.IsNullOrWhiteSpace(changes?.FreelancerResponsibilities) ? current.FreelancerResponsibilities : changes.FreelancerResponsibilities.Trim(),
            TermsAndConditions = string.IsNullOrWhiteSpace(changes?.TermsAndConditions) ? current.TermsAndConditions : changes.TermsAndConditions.Trim(),
            Addendum = addendum,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = now,
            ClientAcceptedAtUtc = isClient ? now : null,
            FreelancerAcceptedAtUtc = isClient ? null : now,
            ContractStatus = isClient ? ProjectContractStatus.WaitingForFreelancerAcceptance : ProjectContractStatus.WaitingForClientAcceptance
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
            .OrderBy(milestone => milestone.SortOrder)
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
            .OrderBy(milestone => milestone.SortOrder)
            .ThenBy(milestone => milestone.CreatedAtUtc)
            .ToList();
        if (plan is null or ProjectPaymentPlan.FullProject)
            return $"Full-project payment by PayPal or FMS Admin DuitNow QR after contract acceptance: RM {agreedAmount:N2}. DuitNow requires receipt evidence and administrator verification. The freelancer's net payout is selected and processed by an administrator after customer approval of the final project.";

        var milestoneSchedule = activeMilestones.Count == 0
            ? "No active job steps are currently recorded."
            : string.Join(Environment.NewLine, activeMilestones.Select(milestone =>
                $"{milestone.Title}: {(milestone.PaymentAmount.HasValue ? $"RM {milestone.PaymentAmount.Value:N2}" : "amount not set")}" +
                (milestone.DueDateUtc.HasValue ? $", due {milestone.DueDateUtc.Value:yyyy-MM-dd}" : "")));

        return plan == ProjectPaymentPlan.PerMilestone
            ? $"Per-step payments (agreed total RM {agreedAmount:N2}):{Environment.NewLine}{milestoneSchedule}"
            : $"The agreed total is RM {agreedAmount:N2}. Payment timing must be confirmed in the current contract version.{Environment.NewLine}{milestoneSchedule}";
    }

    private static string BuildDeliverables(IEnumerable<ProjectMilestone> milestones)
    {
        var deliverables = milestones
            .Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
            .OrderBy(milestone => milestone.SortOrder)
            .ThenBy(milestone => milestone.CreatedAtUtc)
            .Select(milestone =>
                $"{milestone.Title}: {milestone.Description ?? "No additional description."}" +
                (milestone.DueDateUtc.HasValue ? $" Due {milestone.DueDateUtc.Value:yyyy-MM-dd}." : ""))
            .ToArray();
        return deliverables.Length == 0
            ? "No job steps were recorded when the contract was created."
            : string.Join(Environment.NewLine, deliverables);
    }

    /// <summary>True only when the latest contract version has been accepted by both parties.</summary>
    public static async Task<bool> IsContractAcceptedAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var latest = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => new { contract.ContractStatus, contract.ClientAcceptedAtUtc, contract.FreelancerAcceptedAtUtc })
            .FirstOrDefaultAsync(token);

        return latest is not null && (latest.ContractStatus is ProjectContractStatus.Active or ProjectContractStatus.Completed
            || latest.ContractStatus == ProjectContractStatus.RevisionRejected
                && latest.ClientAcceptedAtUtc.HasValue && latest.FreelancerAcceptedAtUtc.HasValue);
    }

    /// <summary>
    /// Full-project work is available only after customer payment is confirmed by PayPal or
    /// verified by an administrator for DuitNow QR. Only an explicitly selected per-step
    /// payment plan follows its existing step-by-step access rules.
    /// </summary>
    public static async Task<bool> IsProjectReadyAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        if (!await IsContractAcceptedAsync(db, jobRequestId, token))
            return false;

        var paymentPlan = await db.JobRequests.AsNoTracking()
            .Where(job => job.JobRequestId == jobRequestId)
            .Select(job => job.PaymentPlan)
            .SingleOrDefaultAsync(token);

        // Full-project payment is the default for newly contracted jobs. Treat a null
        // legacy value as full-project too; only an explicitly selected per-milestone
        // schedule can unlock without a full-project payment record.
        if (paymentPlan == ProjectPaymentPlan.PerMilestone)
            return true;

        return await db.ProjectPayments.AsNoTracking().AnyAsync(payment =>
            payment.JobRequestId == jobRequestId
            && payment.ProjectMilestoneId == null
            && payment.PaymentStatus == PaymentStatus.Successful, token);
    }

    public static async Task<bool> CanViewPaymentsAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var hasContract = await db.ProjectContracts.AsNoTracking()
            .AnyAsync(contract => contract.JobRequestId == jobRequestId, token);
        return !hasContract || await IsContractAcceptedAsync(db, jobRequestId, token);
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
