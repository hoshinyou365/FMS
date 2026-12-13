using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Freelancer))]
public sealed class WalletsController(DB db, PrivateFileStorage privateFiles, FreelancerPayoutService payouts) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken token)
    {
        if (!TryGetUserId(out var freelancerId)) return Forbid();
        var profile = await GetOrCreateProfileAsync(freelancerId, token);

        var payments = await db.ProjectPayments
            .Where(item => item.FreelancerId == freelancerId && item.PaymentStatus == PaymentStatus.Successful)
            .Include(item => item.JobRequest)
            .OrderByDescending(item => item.PaymentDateUtc)
            .Take(100)
            .ToListAsync(token);

        // Refresh only active PayPal payouts with a known batch ID. The service only
        // reads status from PayPal; it never creates another payout during this refresh.
        foreach (var payment in payments.Where(item =>
            item.PayoutMethod == FreelancerPayoutMethod.PayPal
            && !string.IsNullOrWhiteSpace(item.PayPalPayoutBatchId)
            && (item.PayoutStatus is PayoutStatus.Pending or PayoutStatus.Processing)))
        {
            await payouts.RefreshExistingPayoutAsync(payment, token);
        }

        return View(new FreelancerWalletViewModel
        {
            PayPalPayoutEmail = profile.PayPalPayoutEmail,
            DuitNowQrFileName = profile.DuitNowQrFileName,
            GrossEarnings = payments.Sum(item => item.Amount),
            PlatformCommission = payments.Sum(item => item.PlatformCommission ?? 0m),
            NetEarnings = payments.Sum(item => item.FreelancerNetAmount ?? 0m),
            PaidOut = payments.Where(item => item.PayoutStatus == PayoutStatus.Paid).Sum(item => item.FreelancerNetAmount ?? 0m),
            Processing = payments.Where(item => item.PayoutStatus is PayoutStatus.AwaitingApproval or PayoutStatus.Pending or PayoutStatus.Processing).Sum(item => item.FreelancerNetAmount ?? 0m),
            Payments = payments
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePayPalEmail(PayPalPayoutEmailForm model, CancellationToken token)
    {
        if (!TryGetUserId(out var freelancerId)) return Forbid();
        if (!ModelState.IsValid)
        {
            TempData["WalletError"] = "Enter a valid PayPal email address.";
            return RedirectToAction(nameof(Index));
        }

        var profile = await GetOrCreateProfileAsync(freelancerId, token);
        profile.PayPalPayoutEmail = model.PayPalPayoutEmail.Trim();
        await db.SaveChangesAsync(token);

        TempData["WalletMessage"] = "Your PayPal payout email has been saved. An administrator will choose and process the payout method after the customer approves the completed project.";
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> SaveDuitNowQr(IFormFile? qrImage, CancellationToken token)
    {
        if (!TryGetUserId(out var freelancerId)) return Forbid();
        if (qrImage is null || qrImage.Length == 0)
        {
            TempData["WalletError"] = "Choose your DuitNow QR image first.";
            return RedirectToAction(nameof(Index));
        }
        var extension = Path.GetExtension(Path.GetFileName(qrImage.FileName)).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp"))
        {
            TempData["WalletError"] = "Your payout QR must be a JPG, PNG or WebP image.";
            return RedirectToAction(nameof(Index));
        }

        var profile = await GetOrCreateProfileAsync(freelancerId, token);
        FMS.Models.PrivateFile stored;
        try
        {
            await privateFiles.ValidateAsync(qrImage, 4L * 1024 * 1024, token, [".jpg", ".jpeg", ".png", ".webp"]);
            stored = await privateFiles.SaveAsync(qrImage, freelancerId, 4L * 1024 * 1024, token);
        }
        catch (InvalidDataException exception)
        {
            TempData["WalletError"] = exception.Message;
            return RedirectToAction(nameof(Index));
        }

        var previousStorageName = profile.DuitNowQrStorageName;
        profile.DuitNowQrStorageName = stored.StorageName;
        profile.DuitNowQrFileName = stored.OriginalFileName;
        await db.SaveChangesAsync(token);
        if (!string.IsNullOrWhiteSpace(previousStorageName)) privateFiles.DeleteStored(previousStorageName);
        TempData["WalletMessage"] = "Your DuitNow payout QR has been saved privately. Only authorised FMS administrators can view it for a manual payout.";
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> MyDuitNowQr(CancellationToken token)
    {
        if (!TryGetUserId(out var freelancerId)) return Forbid();
        var profile = await db.FreelancerProfiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.FreelancerId == freelancerId, token);
        if (profile?.DuitNowQrStorageName is null) return NotFound();
        try
        {
            var extension = Path.GetExtension(profile.DuitNowQrFileName ?? "").ToLowerInvariant();
            var contentType = extension is ".jpg" or ".jpeg" ? "image/jpeg" : extension == ".webp" ? "image/webp" : "image/png";
            return File(privateFiles.OpenStored(profile.DuitNowQrStorageName), contentType);
        }
        catch (FileNotFoundException) { return NotFound(); }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RetryPayout(int id, CancellationToken token)
    {
        if (!TryGetUserId(out var freelancerId)) return Forbid();
        var ownsPayment = await db.ProjectPayments.AnyAsync(item => item.ProjectPaymentId == id
            && item.FreelancerId == freelancerId, token);
        if (!ownsPayment) return NotFound();
        TempData["WalletMessage"] = "Payouts are selected and processed by an FMS administrator. Please contact the administrator if your approved project earnings are still awaiting payout.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<FreelancerProfile> GetOrCreateProfileAsync(int freelancerId, CancellationToken token)
    {
        var profile = await db.FreelancerProfiles
            .SingleOrDefaultAsync(item => item.FreelancerId == freelancerId, token);

        if (profile is not null)
            return profile;

        profile = new FreelancerProfile { FreelancerId = freelancerId };
        db.FreelancerProfiles.Add(profile);
        await db.SaveChangesAsync(token);
        return profile;
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
