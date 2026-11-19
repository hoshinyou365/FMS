using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

public sealed class NotificationBellViewComponent(DB db) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!int.TryParse(HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
        {
            return Content(string.Empty);
        }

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
}
