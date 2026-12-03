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

        if (!await CanWorkUnderCurrentContractAsync(jobRequestId, token))
            return Conflict("Both parties must accept the current project contract before approval.");

        var approvedAtUtc = DateTime.UtcNow;
        job.ProjectApprovedAtUtc ??= approvedAtUtc;
        var milestones = await db.ProjectMilestones
            .Where(item => item.JobRequestId == jobRequestId
                && item.Status != MilestoneStatus.Cancelled
                && item.Status != MilestoneStatus.Approved)
            .ToListAsync(token);
        foreach (var milestone in milestones)
        {
            milestone.Status = MilestoneStatus.Approved;
            milestone.UpdatedAtUtc = approvedAtUtc;
            db.ProjectUpdates.Add(new ProjectUpdate
            {
                JobRequestId = jobRequestId,
                AuthorUserId = userId,
                ProjectMilestoneId = milestone.ProjectMilestoneId,
                Content = $"The client approved job step “{milestone.Title}” as part of approving the final project.",
                Kind = ProjectUpdateKind.MilestoneApproved,
                CreatedAtUtc = approvedAtUtc
            });
        }
        await db.SaveChangesAsync(token);
        await notifications.AddAsync(
            job.HiredFreelancerId!.Value,
            NotificationType.ProjectStatus,
            "Final project approved",
            $"The client approved the final work for “{job.Title}”. The customer can now submit the agreed project payment.",
            $"project:approved:{job.JobRequestId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, job.JobRequestId, token);

        TempData["ProgressNotice"] = "Final project approved. The customer can now submit the one-time project payment.";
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
