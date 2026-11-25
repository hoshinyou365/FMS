using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

public sealed class NotificationBellViewComponent(DB db, ILogger<NotificationBellViewComponent> logger) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!int.TryParse(HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Content(string.Empty);
        }

        try
        {
            return View(new NotificationBellViewModel
            {
                UnreadCount = await db.Notifications.CountAsync(notification =>
                    notification.UserId == userId && !notification.IsRead),
                Notifications = await db.Notifications
                    .AsNoTracking()
                    .Where(notification => notification.UserId == userId)
                    .OrderByDescending(notification => notification.CreatedDate)
                    .Take(5)
                    .ToListAsync()
            });
        }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception))
        {
            // Shared navigation must not prevent database error pages from rendering.
            logger.LogWarning("Notification bell unavailable ({FailureType}).", exception.GetType().Name);
            return Content(string.Empty);
        }
    }
}
