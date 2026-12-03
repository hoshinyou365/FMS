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
                item.PaymentPlan,
                item.FinalSubmittedAtUtc,
                item.ProjectApprovedAtUtc,
                ContractStatus = item.Contracts.OrderByDescending(c => c.Version)
                    .Select(c => (ProjectContractStatus?)c.ContractStatus).FirstOrDefault(),
                HasSteps = item.Milestones.Any(s => s.Status != MilestoneStatus.Cancelled),
                HasJobDetails = db.JobDetails.Any(details => details.JobRequestId == item.JobRequestId)
            })
            .SingleOrDefaultAsync(token);
        if (job?.Status != JobRequestStatus.Closed || job.FinalSubmittedAtUtc is null)
            return false;

        // Completed contract versions retain their historic completion record.
        if (!job.ProjectApprovedAtUtc.HasValue && job.ContractStatus != ProjectContractStatus.Completed)
            return false;

        if (!job.HasSteps && job.HasJobDetails)
        {
            var latestProgress = await db.ProgressUpdates.AsNoTracking()
                .Where(update => update.JobDetails.JobRequestId == jobRequestId
                    && update.Status == ProgressUpdateStatus.Submitted)
                .OrderByDescending(update => update.SubmittedAtUtc)
                .Select(update => (int?)update.ProgressPercentage)
                .FirstOrDefaultAsync(token);
            return job.ProjectApprovedAtUtc.HasValue
                && latestProgress == 100
                && await HasVerifiedPaymentsForPlanAsync(db, jobRequestId, job.PaymentPlan, token);
        }

        var milestones = await db.ProjectMilestones.AsNoTracking()
            .Where(item => item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled)
            .Select(item => new { item.ProjectMilestoneId, item.Status })
            .ToListAsync(token);
        if (milestones.Count == 0 || milestones.Any(item => item.Status != MilestoneStatus.Approved))
            return false;

        return job.PaymentPlan switch
        {
            ProjectPaymentPlan.FullProject => await db.ProjectPayments.AnyAsync(payment =>
                payment.JobRequestId == jobRequestId
                && payment.ProjectMilestoneId == null
                && payment.PaymentStatus == PaymentStatus.Successful, token),
            ProjectPaymentPlan.PerMilestone => await db.ProjectPayments
                .Where(payment => payment.JobRequestId == jobRequestId
                    && payment.ProjectMilestoneId.HasValue
                    && milestones.Select(item => item.ProjectMilestoneId).Contains(payment.ProjectMilestoneId.Value)
                    && payment.PaymentStatus == PaymentStatus.Successful)
                .Select(payment => payment.ProjectMilestoneId!.Value)
                .Distinct()
                .CountAsync(token) == milestones.Count,
            _ => false
        };
    }

    public static async Task<bool> HasVerifiedPaymentsForPlanAsync(
        DB db,
        int jobRequestId,
        ProjectPaymentPlan? plan,
        CancellationToken token = default) =>
        plan switch
        {
            ProjectPaymentPlan.FullProject => await db.ProjectPayments.AnyAsync(payment =>
                payment.JobRequestId == jobRequestId
                && payment.ProjectMilestoneId == null
                && payment.PaymentStatus == PaymentStatus.Successful, token),
            ProjectPaymentPlan.PerMilestone => await HasVerifiedMilestonePaymentsAsync(db, jobRequestId, token),
            _ => false
        };

    private static async Task<bool> HasVerifiedMilestonePaymentsAsync(
        DB db,
        int jobRequestId,
        CancellationToken token)
    {
        var activeIds = await db.ProjectMilestones.AsNoTracking()
            .Where(item => item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled)
            .Select(item => item.ProjectMilestoneId)
            .ToListAsync(token);
        if (activeIds.Count == 0)
            return false;

        var verifiedCount = await db.ProjectPayments
            .Where(payment => payment.JobRequestId == jobRequestId
                && payment.ProjectMilestoneId.HasValue
                && activeIds.Contains(payment.ProjectMilestoneId.Value)
                && payment.PaymentStatus == PaymentStatus.Successful)
            .Select(payment => payment.ProjectMilestoneId!.Value)
            .Distinct()
            .CountAsync(token);
        return verifiedCount == activeIds.Count;
    }
}
