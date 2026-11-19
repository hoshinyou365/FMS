using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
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

        if (notification.RelatedProjectId.HasValue
            && notification.NotificationType == NotificationType.Payment
            && User.IsInRole(nameof(UserRole.Customer)))
        {
            return RedirectToAction("Project", "Payments", new { id = notification.RelatedProjectId });
        }

        if (notification.RelatedProjectId.HasValue)
        {
            return RedirectToAction("Details", "Jobs", new { id = notification.RelatedProjectId });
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
