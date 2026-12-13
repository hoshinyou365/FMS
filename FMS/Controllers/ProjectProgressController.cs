using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
public sealed class ProjectProgressController(DB db, NotificationService notifications) : Controller
{
    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveProject(int jobRequestId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == jobRequestId
            && item.CustomerId == userId
            && item.HiredFreelancerId.HasValue
            && item.Status == JobRequestStatus.Closed, token);
        if (job is null) return NotFound();
        if (job.ProjectApprovedAtUtc.HasValue)
            return Conflict("This project has already been marked as complete.");

        var activeStepStatuses = await db.ProjectMilestones
            .Where(item => item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled)
            .Select(item => item.Status)
            .ToListAsync(token);

        if (activeStepStatuses.Count > 0)
        {
            // For the step-based workflow, each active step must already be approved
            // by the customer. The freelancer does not submit a separate final review.
            if (activeStepStatuses.Any(status => status != MilestoneStatus.Approved))
                return Conflict("Approve every completed step first. Unfinished or revision-requested steps cannot be skipped.");

            var hasApprovedStepWithoutEvidence = await db.ProjectMilestones.AsNoTracking()
                .Where(step => step.JobRequestId == jobRequestId && step.Status == MilestoneStatus.Approved)
                .AnyAsync(step => !db.ProjectSubmissions.Any(submission =>
                    submission.JobRequestId == jobRequestId
                    && submission.ProjectMilestoneId == step.ProjectMilestoneId), token);
            if (hasApprovedStepWithoutEvidence)
                return Conflict("Every approved job step must have its required evidence file. Upload the missing evidence before completing the project.");
        }
        else
        {
            // Backward compatibility for older projects that do not use job steps.
            if (!job.FinalSubmittedAtUtc.HasValue)
                return Conflict("The freelancer must submit the final project before you can approve it.");

            var hasJobDetails = await db.JobDetails.AnyAsync(details => details.JobRequestId == jobRequestId, token);
            if (hasJobDetails)
            {
                var latestProgress = await db.ProgressUpdates.AsNoTracking()
                    .Where(update => update.JobDetails.JobRequestId == jobRequestId
                        && update.Status == ProgressUpdateStatus.Submitted)
                    .OrderByDescending(update => update.SubmittedAtUtc)
                    .Select(update => (int?)update.ProgressPercentage)
                    .FirstOrDefaultAsync(token);
                if (latestProgress != 100)
                    return Conflict("The freelancer must submit the final project with 100% progress before approval.");
            }
        }

        if (!await CanWorkUnderCurrentContractAsync(jobRequestId, token))
            return Conflict("Both parties must accept the current project contract before approval.");

        var paymentIsVerified = await ProjectCompletion.HasVerifiedPaymentsForPlanAsync(
            db, jobRequestId, job.PaymentPlan ?? ProjectPaymentPlan.FullProject, token);
        if (!paymentIsVerified)
            return Conflict("The customer's full project payment must be confirmed before completion can proceed. PayPal is confirmed automatically; DuitNow QR requires administrator verification.");

        job.ProjectApprovedAtUtc = DateTime.UtcNow;

        // Make verified payments available in the admin payout queue. Existing
        // Processing/Paid/Failed statuses are preserved and are not duplicated.
        var verifiedPayments = await db.ProjectPayments
            .Where(payment => payment.JobRequestId == jobRequestId
                && payment.PaymentStatus == PaymentStatus.Successful)
            .ToListAsync(token);
        foreach (var payment in verifiedPayments)
        {
            if (payment.PayoutStatus is null or PayoutStatus.AwaitingApproval)
                payment.PayoutStatus = PayoutStatus.AwaitingApproval;
        }

        await db.SaveChangesAsync(token);
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, job.JobRequestId, token);

        var freelancerMessage = "The client marked the project as done and approved all submitted job steps. Your verified earnings are now awaiting administrator payout processing.";
        await notifications.AddAsync(
            job.HiredFreelancerId!.Value,
            NotificationType.ProjectStatus,
            "Project approved — payout pending",
            freelancerMessage,
            $"project:approved:{job.JobRequestId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);

        TempData["ProgressNotice"] = "Project marked as done. The verified freelancer earnings are now available for administrator payout processing.";
        return RedirectToAction("Workspace", "Jobs", new { id = job.JobRequestId });
    }

    private async Task<bool> CanWorkUnderCurrentContractAsync(int jobRequestId, CancellationToken token)
    {
        var current = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => new { contract.ContractStatus, contract.FreelancerAcceptedAtUtc })
            .FirstOrDefaultAsync(token);
        // Projects created before contracts were introduced retain their existing workflow.
        return current is null || current is { ContractStatus: ProjectContractStatus.Active, FreelancerAcceptedAtUtc: not null };
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
