using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public static class ProjectCompletion
{
    public static async Task<bool> IsCompleteAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var job = await db.JobRequests.AsNoTracking()
            .Where(item => item.JobRequestId == jobRequestId)
            .Select(item => new
            {
                item.Status,
                item.FinalSubmittedAtUtc,
                item.ProjectApprovedAtUtc,
                item.HiredFreelancerId,
                HasJobDetails = db.JobDetails.Any(details => details.JobRequestId == item.JobRequestId)
            })
            .SingleOrDefaultAsync(token);

        if (job?.Status != JobRequestStatus.Closed
            || job.ProjectApprovedAtUtc is null
            || !job.HiredFreelancerId.HasValue)
            return false;

        // The current step-based workflow is complete once the client has approved
        // every active step and then confirms the overall project. A separate final
        // submission click from the freelancer is not required for these projects.
        var activeStepStatuses = await db.ProjectMilestones.AsNoTracking()
            .Where(step => step.JobRequestId == jobRequestId && step.Status != MilestoneStatus.Cancelled)
            .Select(step => step.Status)
            .ToListAsync(token);

        if (activeStepStatuses.Count > 0)
        {
            if (activeStepStatuses.Any(status => status != MilestoneStatus.Approved))
                return false;

            var hasApprovedStepWithoutEvidence = await db.ProjectMilestones.AsNoTracking()
                .Where(step => step.JobRequestId == jobRequestId && step.Status == MilestoneStatus.Approved)
                .AnyAsync(step => !db.ProjectSubmissions.Any(submission =>
                    submission.JobRequestId == jobRequestId
                    && submission.ProjectMilestoneId == step.ProjectMilestoneId), token);
            if (hasApprovedStepWithoutEvidence)
                return false;
        }
        else
        {
            // Keep the previous final-submission flow for legacy projects that do
            // not have job steps.
            if (job.FinalSubmittedAtUtc is null)
                return false;

            if (job.HasJobDetails)
            {
                var latestProgress = await db.ProgressUpdates.AsNoTracking()
                    .Where(update => update.JobDetails.JobRequestId == jobRequestId
                        && update.Status == ProgressUpdateStatus.Submitted)
                    .OrderByDescending(update => update.SubmittedAtUtc)
                    .Select(update => (int?)update.ProgressPercentage)
                    .FirstOrDefaultAsync(token);
                if (latestProgress != 100) return false;
            }
        }

        return await HasVerifiedPaymentsForPlanAsync(db, jobRequestId, ProjectPaymentPlan.FullProject, token);
    }

    // The accepted contract amount is the single source of truth. Verified legacy step payments
    // count toward that amount so projects already in progress are not charged twice.
    public static async Task<bool> HasVerifiedPaymentsForPlanAsync(
        DB db,
        int jobRequestId,
        ProjectPaymentPlan? plan,
        CancellationToken token = default)
    {
        var agreedAmount = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => (decimal?)contract.AgreedAmount)
            .FirstOrDefaultAsync(token);

        if (!agreedAmount.HasValue)
        {
            var hiredFreelancerId = await db.JobRequests.AsNoTracking()
                .Where(job => job.JobRequestId == jobRequestId)
                .Select(job => job.HiredFreelancerId)
                .SingleOrDefaultAsync(token);
            if (!hiredFreelancerId.HasValue) return false;
            agreedAmount = await db.JobProposals
                .Where(proposal => proposal.JobRequestId == jobRequestId
                    && proposal.FreelancerId == hiredFreelancerId.Value)
                .Select(proposal => (decimal?)proposal.BidAmount)
                .SingleOrDefaultAsync(token);
        }

        if (!agreedAmount.HasValue) return false;
        var verifiedTotal = await db.ProjectPayments.AsNoTracking()
            .Where(payment => payment.JobRequestId == jobRequestId
                && payment.PaymentStatus == PaymentStatus.Successful)
            .SumAsync(payment => (decimal?)payment.Amount, token) ?? 0m;

        return verifiedTotal >= agreedAmount.Value;
    }
}
