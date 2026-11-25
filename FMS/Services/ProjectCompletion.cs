using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public static class ProjectCompletion
{
    public static async Task<bool> IsCompleteAsync(DB db, int jobRequestId, CancellationToken token = default)
    {
        var job = await db.JobRequests.AsNoTracking()
            .Where(item => item.JobRequestId == jobRequestId)
            .Select(item => new { item.Status, item.PaymentPlan, item.FinalSubmittedAtUtc })
            .SingleOrDefaultAsync(token);
        if (job?.Status != JobRequestStatus.Closed || job.FinalSubmittedAtUtc is null)
            return false;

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
}
