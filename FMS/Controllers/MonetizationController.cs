using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Freelancer))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MonetizationController(DB db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if (!TryUserId(out var userId)) return Forbid();
        var current = await db.FreelancerSubscriptions.AsNoTracking()
            .Where(item => item.FreelancerId == userId && item.PaymentStatus == PaymentStatus.Successful
                && item.StartsAtUtc <= DateTime.UtcNow && item.ExpiresAtUtc > DateTime.UtcNow)
            .OrderByDescending(item => item.ExpiresAtUtc).FirstOrDefaultAsync();
        return View(new MonetizationPageViewModel
        {
            Services = await db.Services.AsNoTracking().Where(item => item.FreelancerId == userId)
                .OrderBy(item => item.ServiceTitle).ToListAsync(),
            Promotions = await db.ServicePromotions.AsNoTracking().Where(item => item.FreelancerId == userId)
                .Include(item => item.Service).OrderByDescending(item => item.SubmittedAtUtc).Take(30).ToListAsync(),
            Subscriptions = await db.FreelancerSubscriptions.AsNoTracking().Where(item => item.FreelancerId == userId)
                .OrderByDescending(item => item.SubmittedAtUtc).Take(20).ToListAsync(),
            CurrentSubscription = current
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Promote(int serviceId, string packageCode, string transactionReference)
    {
        if (!TryUserId(out var userId)) return Forbid();
        var service = await db.Services.SingleOrDefaultAsync(item => item.ServiceId == serviceId && item.FreelancerId == userId);
        if (service is null) return NotFound();
        var package = packageCode switch
        {
            "WEEK" => (Amount: 10m, Days: 7),
            "MONTH" => (Amount: 25m, Days: 30),
            _ => (Amount: 0m, Days: 0)
        };
        transactionReference = transactionReference?.Trim() ?? "";
        if (package.Amount <= 0 || transactionReference.Length is < 3 or > 200)
        { TempData["MonetizationError"] = "Choose a valid promotion package and enter your bank transfer reference."; return RedirectToAction(nameof(Index)); }
        if (await db.ServicePromotions.AnyAsync(item => item.ServiceId == serviceId && item.PaymentStatus == PaymentStatus.Pending))
        { TempData["MonetizationError"] = "This service already has a promotion awaiting verification."; return RedirectToAction(nameof(Index)); }
        db.ServicePromotions.Add(new ServicePromotion { ServiceId = serviceId, FreelancerId = userId, PackageCode = packageCode, Amount = package.Amount, DurationDays = package.Days, TransactionReference = transactionReference });
        await db.SaveChangesAsync();
        TempData["MonetizationMessage"] = "Promotion payment submitted. Your service will be promoted after an administrator verifies the transfer.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Subscribe(string planCode, string transactionReference)
    {
        if (!TryUserId(out var userId)) return Forbid();
        var plan = planCode switch
        {
            "PRO" => (Amount: 29m, Days: 30),
            "PREMIUM" => (Amount: 59m, Days: 30),
            _ => (Amount: 0m, Days: 0)
        };
        transactionReference = transactionReference?.Trim() ?? "";
        if (plan.Amount <= 0 || transactionReference.Length is < 3 or > 200)
        { TempData["MonetizationError"] = "Choose a valid subscription and enter your bank transfer reference."; return RedirectToAction(nameof(Index)); }
        if (await db.FreelancerSubscriptions.AnyAsync(item => item.FreelancerId == userId && item.PaymentStatus == PaymentStatus.Pending))
        { TempData["MonetizationError"] = "You already have a subscription payment awaiting verification."; return RedirectToAction(nameof(Index)); }
        db.FreelancerSubscriptions.Add(new FreelancerSubscription { FreelancerId = userId, PlanCode = planCode, Amount = plan.Amount, DurationDays = plan.Days, TransactionReference = transactionReference });
        await db.SaveChangesAsync();
        TempData["MonetizationMessage"] = "Subscription payment submitted. Your plan will start after administrator verification.";
        return RedirectToAction(nameof(Index));
    }

    private bool TryUserId(out int userId) => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
