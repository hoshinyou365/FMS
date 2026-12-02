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
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == jobRequestId
            && item.CustomerId == userId
            && item.HiredFreelancerId.HasValue
            && item.Status == JobRequestStatus.Closed, token);
        if (job is null)
            return NotFound();

        var activeStepStatuses = await db.ProjectMilestones.AsNoTracking()
            .Where(step => step.JobRequestId == jobRequestId && step.Status != MilestoneStatus.Cancelled)
            .Select(step => step.Status)
            .ToListAsync(token);
        if (activeStepStatuses.Count > 0
            && activeStepStatuses.Any(status => status != MilestoneStatus.Approved))
            return Conflict("The client must approve every completed job step before approving project completion.");

        if (!job.FinalSubmittedAtUtc.HasValue
            || !await CanWorkUnderCurrentContractAsync(jobRequestId, token)
            || !await ProjectCompletion.HasVerifiedPaymentsForPlanAsync(db, jobRequestId, job.PaymentPlan, token))
            return Conflict("The freelancer must submit the project, every step must be approved, and all payments for the selected plan must be verified.");

        job.ProjectApprovedAtUtc ??= DateTime.UtcNow;
        await db.SaveChangesAsync(token);
        await notifications.AddAsync(
            job.HiredFreelancerId!.Value,
            NotificationType.ProjectStatus,
            "Project completion approved",
            $"The client approved completion of “{job.Title}”.",
            $"project:approved:{job.JobRequestId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, job.JobRequestId, token);
        TempData["ProgressNotice"] = "Project completion approved. The project record is now complete.";
        return RedirectToAction("Workspace", "Jobs", new { id = job.JobRequestId });
    }

    private async Task<bool> CanWorkUnderCurrentContractAsync(int jobRequestId, CancellationToken token)
    {
        var current = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => new { contract.ContractStatus, contract.FreelancerAcceptedAtUtc })
            .FirstOrDefaultAsync(token);
        return current is { ContractStatus: ProjectContractStatus.Active, FreelancerAcceptedAtUtc: not null };
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
