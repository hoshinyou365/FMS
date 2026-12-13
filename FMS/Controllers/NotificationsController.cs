using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer,Admin,SuperAdmin")]
public sealed class NotificationsController(DB db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(NotificationType? type = null)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        if (type.HasValue && !Enum.IsDefined(type.Value))
        {
            return BadRequest();
        }

        var notifications = db.Notifications
            .AsNoTracking()
            .Where(notification => notification.UserId == userId);
        if (type.HasValue)
        {
            notifications = notifications.Where(notification => notification.NotificationType == type.Value);
        }

        return View(new NotificationListViewModel
        {
            Notifications = await notifications
                .OrderByDescending(notification => notification.CreatedDate)
                .Take(100)
                .ToListAsync(),
            SelectedType = type,
            UnreadCount = await db.Notifications.CountAsync(notification =>
                notification.UserId == userId && !notification.IsRead)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Open(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var notification = await db.Notifications.SingleOrDefaultAsync(item =>
            item.NotificationId == id && item.UserId == userId);
        if (notification is null)
        {
            return NotFound();
        }

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            await db.SaveChangesAsync();
        }

        if (User.IsAdministrator() && notification.EventKey.StartsWith("enquiry:new:", StringComparison.Ordinal))
        {
            var parts = notification.EventKey.Split(':');
            if (parts.Length >= 3 && int.TryParse(parts[2], out var enquiryId))
                return RedirectToAction("Details", "Enquiries", new { id = enquiryId });
        }

        if (notification.RelatedProjectId is int projectId)
        {
            var customer = User.IsInRole(nameof(UserRole.Customer));
            var job = await db.JobRequests.AsNoTracking().Where(j => j.JobRequestId == projectId)
                .Select(j => new { j.CustomerId, j.HiredFreelancerId, j.Status,
                    ServiceInvitationFreelancerId = j.ServiceOrderInvitation == null ? (int?)null : j.ServiceOrderInvitation.FreelancerId,
                    Applied = j.Proposals.Any(p => p.FreelancerId == userId) }).SingleOrDefaultAsync();
            if (job == null || customer && job.CustomerId != userId ||
                !customer && job.HiredFreelancerId != userId && !job.Applied && job.Status != JobRequestStatus.Open ||
                !customer && job.ServiceInvitationFreelancerId.HasValue && job.ServiceInvitationFreelancerId.Value != userId)
            {
                TempData["ProgressNotice"] = "This job is no longer available. Your current jobs are listed below.";
                return RedirectToAction("Index", "Jobs");
            }
            var participant = job.HiredFreelancerId.HasValue && (customer || job.HiredFreelancerId == userId);
            if (participant)
            {
                var parts = notification.EventKey.Split(':');
                if (parts is ["job-step", "progress" or "revision" or "approved" or "evidence" or "updated", var step, ..]
                    && int.TryParse(step, out var stepId) && await db.ProjectMilestones.AnyAsync(s =>
                        s.ProjectMilestoneId == stepId && s.JobRequestId == projectId))
                    return RedirectToAction("Step", "Jobs", new { id = stepId });

                var serviceOrderAccepted = parts.Length >= 2
                    && parts[0] == "service-order" && parts[1] == "accepted";
                if (parts[0] == "contract" || serviceOrderAccepted || notification.NotificationType == NotificationType.Payment)
                {
                    var contract = await db.ProjectContracts.Where(c => c.JobRequestId == projectId)
                        .OrderByDescending(c => c.Version).Select(c => new { c.ProjectContractId, c.ContractStatus }).FirstOrDefaultAsync();
                    if (contract != null && (parts[0] == "contract" || serviceOrderAccepted || contract.ContractStatus is not (ProjectContractStatus.Active or ProjectContractStatus.Completed)))
                        return RedirectToAction("Details", "Contracts", new { id = contract.ProjectContractId });
                    if (customer && notification.NotificationType == NotificationType.Payment && job.Status != JobRequestStatus.Cancelled)
                        return RedirectToAction("Project", "Payments", new { id = projectId });
                }
                return RedirectToAction("Workspace", "Jobs", new { id = projectId });
            }
            var fragment = job.ServiceInvitationFreelancerId.HasValue ? "service-order"
                : customer && job.Status == JobRequestStatus.Open ? "proposals" : null;
            return RedirectToAction("Details", "Jobs", new { id = projectId }, fragment);
        }

        return RedirectToAction(nameof(Index), new { type = notification.NotificationType });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkRead(int id, string? returnUrl)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var notification = await db.Notifications.SingleOrDefaultAsync(item =>
            item.NotificationId == id && item.UserId == userId);
        if (notification is null)
        {
            return NotFound();
        }

        notification.IsRead = true;
        await db.SaveChangesAsync();
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MarkAllRead(string? returnUrl)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        await db.Notifications
            .Where(notification => notification.UserId == userId && !notification.IsRead)
            .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.IsRead, true));

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
