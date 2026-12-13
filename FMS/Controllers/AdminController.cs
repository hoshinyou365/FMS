using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FMS.Controllers;

[Authorize(Policy = AccessControl.Administrators)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminController(DB db, NotificationService notifications, AccountAdministrationService accounts, ILogger<AdminController> logger, DuitNowQrStorage duitNowQr, PrivateFileStorage privateFiles, FreelancerPayoutService payouts, IOptions<PayPalOptions> paypalOptions) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? roleFilter)
    {
        var users = db.Users.AsNoTracking();
        var normalizedSearch = search?.Trim();

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            users = users.Where(user => user.FullName.Contains(normalizedSearch)
                || user.Email.Contains(normalizedSearch));
        }

        if (roleFilter is nameof(UserRole.Customer) or nameof(UserRole.Freelancer) or nameof(UserRole.Admin) or nameof(UserRole.SuperAdmin))
        {
            var role = Enum.Parse<UserRole>(roleFilter);
            users = users.Where(user => user.Role == role);
        }
        else
        {
            roleFilter = "";
        }

        var model = new AdminDashboardViewModel
        {
            Search = normalizedSearch,
            RoleFilter = roleFilter,
            TotalAccounts = await db.Users.CountAsync(),
            CustomerCount = await db.Users.CountAsync(user => user.Role == UserRole.Customer),
            FreelancerCount = await db.Users.CountAsync(user => user.Role == UserRole.Freelancer),
            AdminCount = await db.Users.CountAsync(user => user.Role == UserRole.Admin),
            Accounts = await users.OrderByDescending(user => user.CreatedAtUtc).ToListAsync()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRole(int id, AccountRoleChange form, string? search, string? roleFilter, CancellationToken token)
    {
        if (!ModelState.IsValid) return BadRequest("Provide a role, a reason, and the current account version.");
        if (form.Role is not (UserRole.Customer or UserRole.Freelancer)) return Forbid();
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Forbid();
        try
        {
            var result = await accounts.ChangeAsync(actorId, id, form.Role, null, form.Reason, form.ExpectedVersion!.Value, token);
            if (!result.Succeeded) return StatusCode(result.StatusCode, result.Message);
            TempData["AdminMessage"] = result.Message;
        }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception))
        {
            logger.LogWarning("Account change failed for target {TargetId}; failure type {FailureType}.", id, exception.GetType().Name);
            TempData["AdminError"] = "The change could not be saved. Reload the account and try again.";
        }
        return RedirectToAction(nameof(Index), new { search, roleFilter });
    }

    [HttpGet]
    public async Task<IActionResult> Payments(CancellationToken token)
    {
        var activePayPalPayouts = await db.ProjectPayments
            .Where(payment => payment.PaymentStatus == PaymentStatus.Successful
                && payment.PayoutMethod == FreelancerPayoutMethod.PayPal
                && payment.PayPalPayoutBatchId != null
                && (payment.PayoutStatus == PayoutStatus.Pending || payment.PayoutStatus == PayoutStatus.Processing))
            .OrderBy(payment => payment.PayoutSubmittedAtUtc)
            .Take(50)
            .ToListAsync(token);
        foreach (var payout in activePayPalPayouts)
            await payouts.RefreshExistingPayoutAsync(payout, token);

        var pendingPayments = await db.ProjectPayments.AsNoTracking()
            .Where(payment => payment.PaymentStatus == PaymentStatus.Pending
                && payment.PaymentMethod == PaymentMethod.DuitNowQr
                && payment.ManualReceiptStorageName != null)
            .Include(payment => payment.JobRequest)
            .Include(payment => payment.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(payment => payment.FreelancerProfile).ThenInclude(profile => profile.User)
            .OrderBy(payment => payment.PaymentDateUtc)
            .ToListAsync(token);

        var pendingPayouts = await db.ProjectPayments.AsNoTracking()
            .Where(payment => payment.PaymentStatus == PaymentStatus.Successful
                && payment.JobRequest.ProjectApprovedAtUtc != null
                && (payment.PayoutStatus == null
                    || payment.PayoutStatus == PayoutStatus.AwaitingApproval
                    || payment.PayoutStatus == PayoutStatus.AwaitingSetup
                    || payment.PayoutStatus == PayoutStatus.Failed
                    || payment.PayoutStatus == PayoutStatus.Returned))
            .Include(payment => payment.JobRequest)
            .Include(payment => payment.FreelancerProfile).ThenInclude(profile => profile.User)
            .OrderBy(payment => payment.PayoutSubmittedAtUtc ?? payment.PaymentDateUtc)
            .Take(100)
            .ToListAsync(token);

        return View(new AdminProjectPaymentsViewModel
        {
            PendingPayments = pendingPayments,
            PendingPayouts = pendingPayouts,
            DuitNowQrImageUrl = duitNowQr.Exists ? Url.Action(nameof(DuitNowQrPreview)) : null
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> UploadDuitNowQr(IFormFile? qrImage, CancellationToken token)
    {
        if (qrImage is null)
        {
            TempData["AdminError"] = "Choose your DuitNow QR image first.";
            return RedirectToAction(nameof(Payments));
        }
        try
        {
            await duitNowQr.SaveAsync(qrImage, token);
            TempData["AdminMessage"] = "The FMS DuitNow QR has been saved and is now available on customer checkout pages.";
        }
        catch (InvalidDataException exception)
        {
            TempData["AdminError"] = exception.Message;
        }
        catch (IOException exception)
        {
            logger.LogWarning(exception, "Could not save the administrator DuitNow QR image.");
            TempData["AdminError"] = "The QR image could not be saved. Please try again.";
        }
        return RedirectToAction(nameof(Payments));
    }

    [HttpGet]
    public IActionResult DuitNowQrPreview()
    {
        if (!duitNowQr.Exists) return NotFound();
        return File(duitNowQr.OpenRead(), duitNowQr.ContentType);
    }

    [HttpGet]
    public async Task<IActionResult> PaymentReceipt(int id, CancellationToken token)
    {
        var payment = await db.ProjectPayments.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id, token);
        if (payment?.ManualReceiptStorageName is null) return NotFound();
        try
        {
            var stream = privateFiles.OpenStored(payment.ManualReceiptStorageName);
            var ext = Path.GetExtension(payment.ManualReceiptFileName ?? "").ToLowerInvariant();
            var contentType = ext switch
            {
                ".pdf" => "application/pdf",
                ".jpg" or ".jpeg" => "image/jpeg",
                ".webp" => "image/webp",
                _ => "image/png"
            };
            return File(stream, contentType);
        }
        catch (FileNotFoundException) { return NotFound(); }
    }

    [HttpGet]
    public async Task<IActionResult> FreelancerPayoutQr(int id, CancellationToken token)
    {
        var qrStorageName = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.FreelancerId == id)
            .Select(profile => profile.DuitNowQrStorageName)
            .SingleOrDefaultAsync(token);
        if (string.IsNullOrWhiteSpace(qrStorageName)) return NotFound();
        var fileName = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.FreelancerId == id)
            .Select(profile => profile.DuitNowQrFileName)
            .SingleOrDefaultAsync(token);
        var extension = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        var contentType = extension is ".jpg" or ".jpeg" ? "image/jpeg" : extension == ".webp" ? "image/webp" : "image/png";
        try { return File(privateFiles.OpenStored(qrStorageName), contentType); }
        catch (FileNotFoundException) { return NotFound(); }
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendPayPalPayout(int id, CancellationToken token)
    {
        var payment = await db.ProjectPayments.Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id, token);
        if (payment is null) return NotFound();
        if (payment.PaymentStatus != PaymentStatus.Successful || !payment.JobRequest.ProjectApprovedAtUtc.HasValue)
            return BadRequest("The customer must have paid and approved the completed project before a freelancer payout can be sent.");
        if (payment.PayoutStatus == PayoutStatus.Paid)
        {
            TempData["AdminMessage"] = "PayPal confirms that this freelancer payout has been completed.";
            return RedirectToAction(nameof(Payments));
        }
        if ((payment.PayoutStatus is PayoutStatus.Processing or PayoutStatus.Pending)
            && payment.PayoutSubmittedAtUtc.HasValue)
        {
            await payouts.RefreshExistingPayoutAsync(payment, token);
            TempData["AdminMessage"] = payment.PayoutStatus == PayoutStatus.Paid
                ? "PayPal confirms that this freelancer payout has been completed."
                : $"PayPal currently reports this payout as {payment.PayoutStatus}. FMS has checked the existing payout and has not sent a duplicate.";
            return RedirectToAction(nameof(Payments));
        }
        var receiverEmail = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.FreelancerId == payment.FreelancerId)
            .Select(profile => profile.PayPalPayoutEmail).SingleOrDefaultAsync(token);
        if (string.IsNullOrWhiteSpace(receiverEmail))
        {
            TempData["AdminError"] = "The freelancer has not saved a PayPal payout email.";
            return RedirectToAction(nameof(Payments));
        }
        await payouts.SubmitAsync(payment, token);
        TempData["AdminMessage"] = payment.PayoutStatus switch
        {
            PayoutStatus.Paid => "PayPal confirms the freelancer payout is complete.",
            PayoutStatus.Processing or PayoutStatus.Pending => "The PayPal payout was submitted. It is usually processed within a few minutes, but PayPal may delay or hold a transfer for review.",
            PayoutStatus.AwaitingSetup => "The freelancer must finish PayPal payout setup.",
            _ => payment.PayoutFailureReason ?? "PayPal could not confirm the payout. Check the PayPal dashboard before retrying."
        };
        return RedirectToAction(nameof(Payments));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CompleteDuitNowPayout(ManualPayoutCompletionModel model, CancellationToken token)
    {
        if (!ModelState.IsValid) return BadRequest("Enter the bank transfer reference before completing the payout.");
        var payment = await db.ProjectPayments.Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == model.PaymentId, token);
        if (payment is null) return NotFound();
        if (payment.PaymentStatus != PaymentStatus.Successful || !payment.JobRequest.ProjectApprovedAtUtc.HasValue)
            return BadRequest("The customer must have paid and approved the completed project before a freelancer payout can be completed.");
        if (payment.PayoutStatus is PayoutStatus.Paid or PayoutStatus.Pending or PayoutStatus.Processing)
            return BadRequest("This project payout is already completed or is being processed through PayPal. Confirm its final status before using another payout method.");
        var freelancerQr = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.FreelancerId == payment.FreelancerId)
            .Select(profile => profile.DuitNowQrStorageName).SingleOrDefaultAsync(token);
        if (string.IsNullOrWhiteSpace(freelancerQr))
        {
            TempData["AdminError"] = "The freelancer has not uploaded a DuitNow QR code.";
            return RedirectToAction(nameof(Payments));
        }
        var adminId = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var parsedAdminId) ? parsedAdminId : 0;
        if (adminId <= 0) return Forbid();

        // Claim the payout in one conditional database update. If PayPal has already
        // claimed it (Pending / Processing), this manual route cannot pay it a second time.
        var payoutTime = DateTime.UtcNow;
        var claimed = await db.ProjectPayments
            .Where(item => item.ProjectPaymentId == payment.ProjectPaymentId
                && item.PaymentStatus == PaymentStatus.Successful
                && (item.PayoutStatus == null
                    || item.PayoutStatus == PayoutStatus.AwaitingApproval
                    || item.PayoutStatus == PayoutStatus.AwaitingSetup
                    || item.PayoutStatus == PayoutStatus.Failed
                    || item.PayoutStatus == PayoutStatus.Returned))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.PayoutMethod, (FreelancerPayoutMethod?)FreelancerPayoutMethod.DuitNowQr)
                .SetProperty(item => item.PayoutStatus, (PayoutStatus?)PayoutStatus.Paid)
                .SetProperty(item => item.PayoutTransactionReference, model.TransactionReference.Trim())
                .SetProperty(item => item.PayoutSubmittedAtUtc, (DateTime?)payoutTime)
                .SetProperty(item => item.PayoutCompletedAtUtc, (DateTime?)payoutTime)
                .SetProperty(item => item.PayPalReceiverEmail, (string?)null)
                .SetProperty(item => item.PayPalPayoutBatchId, (string?)null)
                .SetProperty(item => item.PayPalPayoutItemId, (string?)null)
                .SetProperty(item => item.PayPalSenderBatchId, (string?)null)
                .SetProperty(item => item.PayoutFailureReason, (string?)null), token);
        if (claimed == 0)
            return BadRequest("This payout has already been claimed by another payout method or is being processed. Refresh the page and check its current status.");

        await notifications.AddAsync(payment.FreelancerId, NotificationType.Payment,
            "Freelancer payout completed",
            $"The administrator recorded a DuitNow payout of RM {(payment.FreelancerNetAmount ?? 0m):N2} for project '{payment.JobRequest.Title}'. Reference: {payment.PayoutTransactionReference}.",
            $"project-payout:duitnow:completed:{payment.ProjectPaymentId}",
            projectId: payment.JobRequestId);
        await db.SaveChangesAsync(token);
        TempData["AdminMessage"] = "The manual DuitNow payout was recorded as completed. Make sure the bank transfer has actually been sent before using this action.";
        return RedirectToAction(nameof(Payments));
    }

    [HttpGet]
    public async Task<IActionResult> Projects(string? search, JobRequestStatus? status)
    {
        var jobs = db.JobRequests.AsNoTracking();
        search = search?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
            jobs = jobs.Where(job => job.Title.Contains(search) || job.Description.Contains(search));
        if (status.HasValue && Enum.IsDefined(status.Value))
            jobs = jobs.Where(job => job.Status == status.Value);
        else
            status = null;

        ViewData["Search"] = search;
        ViewData["Status"] = status;
        return View(await jobs
            .Include(job => job.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(job => job.HiredFreelancer).ThenInclude(profile => profile!.User)
            .Include(job => job.Proposals)
            .OrderByDescending(job => job.CreatedAtUtc)
            .Take(100)
            .ToListAsync());
    }

    [HttpGet]
    public async Task<IActionResult> ProjectDetails(int id)
    {
        var job = await db.JobRequests.AsNoTracking()
            .Include(item => item.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(item => item.HiredFreelancer).ThenInclude(profile => profile!.User)
            .SingleOrDefaultAsync(item => item.JobRequestId == id);
        if (job is null)
            return NotFound();

        return View(new AdminProjectDetailsViewModel
        {
            Job = job,
            Applications = await db.JobProposals.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .Include(item => item.ResumeFile)
                .OrderByDescending(item => item.SubmittedAtUtc)
                .ToListAsync(),
            Milestones = await db.ProjectMilestones.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .OrderBy(item => item.CreatedAtUtc).ToListAsync(),
            Payments = await db.ProjectPayments.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .OrderByDescending(item => item.PaymentDateUtc).ToListAsync(),
            Updates = await db.ProjectUpdates.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.Author).Include(item => item.Milestone)
                .OrderByDescending(item => item.CreatedAtUtc).ToListAsync(),
            Submissions = await db.ProjectSubmissions.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.PrivateFile)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .OrderByDescending(item => item.UploadedAtUtc).ToListAsync(),
            JobDetails = await db.JobDetails.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.ReferenceFiles).ThenInclude(reference => reference.PrivateFile)
                .SingleOrDefaultAsync(),
            ProgressUpdates = await db.ProgressUpdates.AsNoTracking()
                .Where(item => item.JobDetails.JobRequestId == id)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .Include(item => item.ProofFile)
                .OrderByDescending(item => item.CreatedAtUtc).ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyProjectPayment(int id, int attemptNumber)
    {
        var projectId = await db.ProjectPayments.Where(p => p.ProjectPaymentId == id)
            .Select(p => p.JobRequestId).SingleOrDefaultAsync();
        await using var transaction = await ProjectWrite.BeginAsync(db, projectId);
        var payment = await db.ProjectPayments
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id);
        if (payment is null)
        {
            return NotFound();
        }

        if (payment.AttemptNumber != attemptNumber || payment.PaymentStatus != PaymentStatus.Pending
            || payment.PaymentMethod != PaymentMethod.DuitNowQr
            || string.IsNullOrWhiteSpace(payment.TransactionReference)
            || string.IsNullOrWhiteSpace(payment.ManualReceiptStorageName))
        {
            return BadRequest("Only pending DuitNow submissions with a transaction reference and receipt can be verified.");
        }

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId))
            return Forbid();

        var commissionPercent = paypalOptions.Value.PlatformCommissionPercent;
        if (commissionPercent is < 0m or > 100m) return BadRequest("The configured FMS commission is invalid.");
        var commission = decimal.Round(payment.Amount * commissionPercent / 100m, 2, MidpointRounding.AwayFromZero);
        payment.PaymentStatus = PaymentStatus.Successful;
        payment.VerifiedAtUtc = DateTime.UtcNow;
        payment.VerifiedByAdminId = adminId;
        payment.CurrencyCode = "MYR";
        payment.PlatformCommission = commission;
        payment.FreelancerNetAmount = payment.Amount - commission;
        payment.PayoutStatus = PayoutStatus.AwaitingApproval;
        payment.PayoutMethod = null;
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, payment.JobRequestId);
        await transaction.CommitAsync();

        TempData["AdminMessage"] = "DuitNow payment verified. The project workspace is unlocked. Choose PayPal or manual DuitNow when the customer approves the completed project.";
        return RedirectToAction(nameof(Payments));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectProjectPayment(int id, int attemptNumber)
    {
        var projectId = await db.ProjectPayments.Where(p => p.ProjectPaymentId == id)
            .Select(p => p.JobRequestId).SingleOrDefaultAsync();
        await using var transaction = await ProjectWrite.BeginAsync(db, projectId);
        var payment = await db.ProjectPayments
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id);
        if (payment is null)
        {
            return NotFound();
        }

        if (payment.AttemptNumber != attemptNumber || payment.PaymentStatus != PaymentStatus.Pending
            || payment.PaymentMethod != PaymentMethod.DuitNowQr)
        {
            return BadRequest("Only pending DuitNow QR submissions can be rejected here.");
        }

        payment.PaymentStatus = PaymentStatus.Failed;
        payment.VerifiedAtUtc = null;
        payment.VerifiedByAdminId = null;
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["AdminMessage"] = "Project payment marked as unverified; the client was notified.";
        return RedirectToAction(nameof(Payments));
    }
}
