using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Policy = AccessControl.Administrators)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminMonetizationController(DB db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index() => View(new AdminMonetizationViewModel
    {
        PendingPromotions = await db.ServicePromotions.AsNoTracking().Where(item => item.PaymentStatus == PaymentStatus.Pending)
            .Include(item => item.Service).Include(item => item.FreelancerProfile).ThenInclude(item => item.User)
            .OrderBy(item => item.SubmittedAtUtc).ToListAsync(),
        PendingSubscriptions = await db.FreelancerSubscriptions.AsNoTracking().Where(item => item.PaymentStatus == PaymentStatus.Pending)
            .Include(item => item.FreelancerProfile).ThenInclude(item => item.User)
            .OrderBy(item => item.SubmittedAtUtc).ToListAsync(),
        Commissions = await db.PlatformCommissions.AsNoTracking().Include(item => item.JobRequest)
            .Include(item => item.FreelancerProfile).ThenInclude(item => item.User)
            .OrderByDescending(item => item.CreatedAtUtc).Take(100).ToListAsync(),
        TotalCommission = await db.PlatformCommissions.SumAsync(item => (decimal?)item.CommissionAmount) ?? 0m
    });

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyPromotion(long id)
    {
        var item = await db.ServicePromotions.SingleOrDefaultAsync(row => row.ServicePromotionId == id);
        if (item is null) return NotFound();
        if (item.PaymentStatus != PaymentStatus.Pending) return Conflict("Only pending promotion payments can be verified.");
        if (!TryAdminId(out var adminId)) return Forbid();
        var now = DateTime.UtcNow; item.PaymentStatus = PaymentStatus.Successful; item.VerifiedAtUtc = now; item.VerifiedByAdminId = adminId; item.StartsAtUtc = now; item.ExpiresAtUtc = now.AddDays(item.DurationDays);
        await db.SaveChangesAsync(); TempData["AdminMessage"] = "Service promotion activated."; return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectPromotion(long id)
    {
        var item = await db.ServicePromotions.SingleOrDefaultAsync(row => row.ServicePromotionId == id);
        if (item is null) return NotFound(); if (item.PaymentStatus != PaymentStatus.Pending) return Conflict("Only pending payments can be rejected.");
        item.PaymentStatus = PaymentStatus.Failed; await db.SaveChangesAsync(); TempData["AdminMessage"] = "Promotion payment rejected."; return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifySubscription(long id)
    {
        var item = await db.FreelancerSubscriptions.SingleOrDefaultAsync(row => row.FreelancerSubscriptionId == id);
        if (item is null) return NotFound(); if (item.PaymentStatus != PaymentStatus.Pending) return Conflict("Only pending subscription payments can be verified.");
        if (!TryAdminId(out var adminId)) return Forbid();
        var now = DateTime.UtcNow;
        var currentExpiry = await db.FreelancerSubscriptions.Where(row => row.FreelancerId == item.FreelancerId && row.PaymentStatus == PaymentStatus.Successful && row.ExpiresAtUtc > now).MaxAsync(row => (DateTime?)row.ExpiresAtUtc);
        item.PaymentStatus = PaymentStatus.Successful; item.VerifiedAtUtc = now; item.VerifiedByAdminId = adminId; item.StartsAtUtc = currentExpiry ?? now; item.ExpiresAtUtc = (currentExpiry ?? now).AddDays(item.DurationDays);
        await db.SaveChangesAsync(); TempData["AdminMessage"] = "Freelancer subscription activated."; return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectSubscription(long id)
    {
        var item = await db.FreelancerSubscriptions.SingleOrDefaultAsync(row => row.FreelancerSubscriptionId == id);
        if (item is null) return NotFound(); if (item.PaymentStatus != PaymentStatus.Pending) return Conflict("Only pending payments can be rejected.");
        item.PaymentStatus = PaymentStatus.Failed; await db.SaveChangesAsync(); TempData["AdminMessage"] = "Subscription payment rejected."; return RedirectToAction(nameof(Index));
    }

    private bool TryAdminId(out int id) => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out id);
}
