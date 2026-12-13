using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Customer))]
public sealed class PaymentsController(
    DB db,
    NotificationService notifications,
    PayPalApiClient paypal,
    PrivateFileStorage privateFiles,
    DuitNowQrStorage duitNowQr,
    IOptions<PayPalOptions> paypalOptions,
    ILogger<PaymentsController> logger,
    FreelancerPayoutService payouts) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Project(int id, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();

        var job = await db.JobRequests.AsNoTracking()
            .Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item => item.JobRequestId == id
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue, token);
        if (job is null) return NotFound();
        if (!await ProjectContractWorkflow.CanViewPaymentsAsync(db, job.JobRequestId, token))
            return Conflict("Both parties must accept the project contract before payment can proceed.");
        if (job.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            return Conflict("This project uses per-milestone payments. The current PayPal checkout supports full-project payments only.");

        var agreedAmount = await AcceptedContractAmountAsync(job.JobRequestId, job.HiredFreelancerId!.Value, token);
        if (!agreedAmount.HasValue) return Conflict("The accepted proposal or contract amount could not be found.");

        var receiverEmail = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.FreelancerId == job.HiredFreelancerId.Value)
            .Select(profile => profile.PayPalPayoutEmail)
            .SingleOrDefaultAsync(token);
        var hasPendingManualVerification = job.ProjectPayments.Any(payment =>
            payment.ProjectMilestoneId is null && payment.PaymentMethod == PaymentMethod.DuitNowQr
            && payment.PaymentStatus == PaymentStatus.Pending);

        return View(new ProjectPaymentPageViewModel
        {
            Job = job,
            AcceptedBidAmount = agreedAmount.Value,
            Payments = job.ProjectPayments.OrderByDescending(payment => payment.PaymentDateUtc).ToList(),
            AmountDue = Math.Max(0m, agreedAmount.Value - job.ProjectPayments
                .Where(payment => payment.PaymentStatus == PaymentStatus.Successful).Sum(payment => payment.Amount)),
            PayPalClientId = paypal.ClientId,
            PayPalMode = paypalOptions.Value.Mode,
            CurrencyCode = paypal.Currency,
            FreelancerPayPalEmail = receiverEmail,
            PayPalConfigured = paypal.IsConfigured,
            DuitNowQrAvailable = duitNowQr.Exists,
            DuitNowQrImageUrl = duitNowQr.Exists ? Url.Action(nameof(DuitNowQr)) : null,
            HasPendingManualVerification = hasPendingManualVerification,
            PlatformCommissionPercent = paypalOptions.Value.PlatformCommissionPercent
        });
    }

    [HttpGet]
    public IActionResult DuitNowQr()
    {
        if (!duitNowQr.Exists) return NotFound();
        return File(duitNowQr.OpenRead(), duitNowQr.ContentType, enableRangeProcessing: true);
    }

    /// <summary>Submits a DuitNow transfer reference and private receipt for admin verification.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> SubmitDuitNowPayment(DuitNowPaymentSubmissionModel model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        if (!ModelState.IsValid || model.Receipt is null)
        {
            TempData["PaymentError"] = "Enter the bank transaction reference and upload your payment receipt.";
            return RedirectToAction(nameof(Project), new { id = model.JobRequestId });
        }
        if (!duitNowQr.Exists)
        {
            TempData["PaymentError"] = "The administrator has not uploaded the FMS DuitNow QR code yet.";
            return RedirectToAction(nameof(Project), new { id = model.JobRequestId });
        }
        var extension = Path.GetExtension(Path.GetFileName(model.Receipt.FileName)).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png" or ".webp" or ".pdf"))
        {
            TempData["PaymentError"] = "Upload a JPG, PNG, WebP or PDF payment receipt.";
            return RedirectToAction(nameof(Project), new { id = model.JobRequestId });
        }
        if (!await HasValidReceiptSignatureAsync(model.Receipt, extension, token))
        {
            TempData["PaymentError"] = "The uploaded evidence does not match its file type. Please upload a valid image or PDF receipt.";
            return RedirectToAction(nameof(Project), new { id = model.JobRequestId });
        }

        var job = await db.JobRequests.Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId
                && item.CustomerId == userId && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue, token);
        if (job is null) return NotFound();
        if (!await ProjectContractWorkflow.CanViewPaymentsAsync(db, job.JobRequestId, token))
            return Conflict("Both parties must accept the current project contract before payment can proceed.");
        if (job.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            return Conflict("DuitNow QR checkout currently supports full-project payment only.");

        var agreedAmount = await AcceptedContractAmountAsync(job.JobRequestId, job.HiredFreelancerId!.Value, token);
        if (!agreedAmount.HasValue) return Conflict("The accepted contract amount could not be found.");
        var paidBefore = job.ProjectPayments.Where(payment => payment.PaymentStatus == PaymentStatus.Successful).Sum(payment => payment.Amount);
        var amountDue = decimal.Round(Math.Max(0m, agreedAmount.Value - paidBefore), 2, MidpointRounding.AwayFromZero);
        if (amountDue <= 0m) return Conflict("The project payment has already been verified.");

        var payment = job.ProjectPayments.SingleOrDefault(item => item.ProjectMilestoneId is null);
        if (payment is not null && payment.PaymentStatus == PaymentStatus.Pending)
        {
            TempData["PaymentNotice"] = "Your previous payment submission is still awaiting admin verification. Please do not pay again.";
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        }
        if (payment is not null && payment.PaymentStatus == PaymentStatus.Successful)
            return Conflict("This project payment has already been verified.");

        var previousReceiptStorageName = payment?.ManualReceiptStorageName;
        FMS.Models.PrivateFile storedReceipt;
        try
        {
            storedReceipt = await privateFiles.SaveAsync(model.Receipt, userId, 5L * 1024 * 1024, token);
        }
        catch (InvalidDataException exception)
        {
            TempData["PaymentError"] = exception.Message;
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        }

        if (payment is null)
        {
            payment = new ProjectPayment
            {
                JobRequestId = job.JobRequestId,
                CustomerId = job.CustomerId,
                FreelancerId = job.HiredFreelancerId.Value,
                ProjectMilestoneId = null,
                Amount = amountDue,
                AttemptNumber = 1,
                PaymentDateUtc = DateTime.UtcNow
            };
            db.ProjectPayments.Add(payment);
        }
        else
        {
            payment.AttemptNumber++;
            payment.PayPalOrderId = null;
            payment.PayPalCaptureId = null;
            payment.VerifiedAtUtc = null;
            payment.VerifiedByAdminId = null;
            payment.PlatformCommission = null;
            payment.FreelancerNetAmount = null;
            payment.PayoutStatus = null;
            payment.PayoutMethod = null;
            payment.PayoutTransactionReference = null;
            payment.PayoutSubmittedAtUtc = null;
            payment.PayoutCompletedAtUtc = null;
            payment.PayoutFailureReason = null;
            payment.PayPalPayoutBatchId = null;
            payment.PayPalPayoutItemId = null;
            payment.PayPalSenderBatchId = null;
            payment.PayPalReceiverEmail = null;
        }

        payment.Amount = amountDue;
        payment.PaymentMethod = PaymentMethod.DuitNowQr;
        payment.PaymentStatus = PaymentStatus.Pending;
        payment.CurrencyCode = "MYR";
        payment.TransactionReference = model.TransactionReference.Trim();
        payment.ManualReceiptStorageName = storedReceipt.StorageName;
        payment.ManualReceiptFileName = storedReceipt.OriginalFileName;
        payment.PaymentDateUtc = DateTime.UtcNow;
        job.PaymentPlan = ProjectPaymentPlan.FullProject;
        await db.SaveChangesAsync(token);
        if (!string.IsNullOrWhiteSpace(previousReceiptStorageName)
            && !string.Equals(previousReceiptStorageName, storedReceipt.StorageName, StringComparison.Ordinal))
            privateFiles.DeleteStored(previousReceiptStorageName);

        var adminIds = await db.Users.Where(user => user.Role == UserRole.Admin || user.Role == UserRole.SuperAdmin)
            .Select(user => user.Id).ToListAsync(token);
        await notifications.AddToUsersAsync(adminIds, NotificationType.Payment,
            "DuitNow payment needs verification",
            $"A customer submitted a DuitNow payment of RM {amountDue:N2} for project '{job.Title}'. Check the bank transaction and receipt.",
            $"duitnow:submitted:{payment.ProjectPaymentId}:attempt:{payment.AttemptNumber}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);

        TempData["PaymentNotice"] = "Your DuitNow payment proof has been submitted. Admin will check the actual bank transaction before marking it paid. You can download the payment PDF below.";
        return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
    }

    [HttpGet]
    public async Task<IActionResult> DownloadPaymentPdf(int id, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        var payment = await db.ProjectPayments.AsNoTracking()
            .Include(item => item.JobRequest)
            .Include(item => item.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id && item.CustomerId == userId, token);
        if (payment is null) return NotFound();

        var verified = payment.PaymentStatus == PaymentStatus.Successful;
        var statusHeading = payment.PaymentStatus switch
        {
            PaymentStatus.Successful when payment.PaymentMethod == PaymentMethod.PayPal => "PAYPAL PAYMENT RECEIPT - CONFIRMED BY PAYPAL",
            PaymentStatus.Successful => "DUITNOW PAYMENT RECEIPT - VERIFIED BY FMS ADMIN",
            PaymentStatus.Failed when payment.PaymentMethod == PaymentMethod.DuitNowQr => "DUITNOW SUBMISSION - REJECTED / NOT VERIFIED",
            PaymentStatus.Failed => "PAYPAL CHECKOUT - NOT COMPLETED",
            PaymentStatus.Pending when payment.PaymentMethod == PaymentMethod.PayPal => "PAYPAL CHECKOUT - PENDING",
            _ => "DUITNOW SUBMISSION - PENDING ADMIN VERIFICATION"
        };
        var verificationLine = payment.PaymentStatus switch
        {
            PaymentStatus.Successful when payment.PaymentMethod == PaymentMethod.PayPal => $"Automatically confirmed by PayPal: {payment.VerifiedAtUtc?.ToLocalTime():dd MMM yyyy, h:mm tt}",
            PaymentStatus.Successful => $"Manually verified by FMS administrator: {payment.VerifiedAtUtc?.ToLocalTime():dd MMM yyyy, h:mm tt}",
            PaymentStatus.Failed when payment.PaymentMethod == PaymentMethod.DuitNowQr => "Verification: Rejected / not verified. Review the FMS payment page before submitting a new payment.",
            PaymentStatus.Failed => "Payment: PayPal did not complete this checkout. Review FMS before trying again.",
            PaymentStatus.Pending when payment.PaymentMethod == PaymentMethod.PayPal => "Payment: Awaiting PayPal checkout confirmation. No FMS administrator approval is required after PayPal confirms the capture. Do not start another payment while this order is active.",
            _ => "Verification: Pending FMS administrator check of the actual bank transaction. Receipt evidence is required."
        };
        var paymentReferenceLabel = payment.PaymentMethod == PaymentMethod.PayPal
            ? "PayPal transaction reference"
            : "Bank transaction reference";
        var confirmationProcessLine = payment.PaymentMethod == PaymentMethod.PayPal
            ? "Payment confirmation: PayPal confirms the payment automatically. FMS administrator approval is not required for customer PayPal payments."
            : "Payment confirmation: Customer must upload receipt evidence. An FMS administrator manually checks the actual bank transaction and approves or rejects the DuitNow submission.";
        var lines = new[]
        {
            "FMS FREELANCE MARKETPLACE SYSTEM",
            statusHeading,
            "",
            $"Payment reference: FMS-PAY-{payment.ProjectPaymentId:D8}",
            $"Project: {payment.JobRequest.Title}",
            $"Customer: {payment.CustomerProfile.User.FullName}",
            $"Freelancer: {payment.FreelancerProfile.User.FullName}",
            $"Amount: RM {payment.Amount:N2}",
            $"Payment method: {payment.PaymentMethod}",
            $"{paymentReferenceLabel}: {payment.TransactionReference ?? "Not supplied"}",
            $"Submitted: {payment.PaymentDateUtc.ToLocalTime():dd MMM yyyy, h:mm tt}",
            $"Payment status: {payment.PaymentStatus}",
            verificationLine,
            verified ? $"FMS commission: RM {(payment.PlatformCommission ?? 0m):N2}" : "FMS commission: Calculated when payment is verified",
            verified ? $"Freelancer net earnings: RM {(payment.FreelancerNetAmount ?? 0m):N2}" : "Freelancer earnings: Calculated when payment is verified",
            $"Freelancer payout method: {payment.PayoutMethod?.ToString() ?? "Not selected"}",
            $"Freelancer payout status: {payment.PayoutStatus?.ToString() ?? "Not started"}",
            $"Payout reference: {payment.PayoutTransactionReference ?? payment.PayPalPayoutBatchId ?? "Not available"}",
            "",
            "Keep this PDF for your records. A pending or rejected record is not proof that funds have been received.",
            confirmationProcessLine
        };
        return File(PaymentPdfGenerator.Generate(lines), "application/pdf", $"FMS-Payment-{payment.ProjectPaymentId}.pdf");
    }

    /// <summary>Creates a PayPal order from the latest mutually accepted contract amount; browser-supplied prices are ignored.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreatePayPalOrder(int jobRequestId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        if (!paypal.IsConfigured) return StatusCode(503, new { message = "PayPal Sandbox is not configured. Ask the developer to add the Sandbox credentials." });

        var job = await db.JobRequests.Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue, token);
        if (job is null) return NotFound();
        if (!await ProjectContractWorkflow.CanViewPaymentsAsync(db, jobRequestId, token))
            return Conflict(new { message = "Both parties must accept the latest project contract before payment can proceed." });
        if (job.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            return Conflict(new { message = "This project has a per-milestone payment schedule. The current automatic PayPal payout workflow supports full-project payments only." });

        var agreedAmount = await AcceptedContractAmountAsync(jobRequestId, job.HiredFreelancerId!.Value, token);
        if (!agreedAmount.HasValue) return Conflict(new { message = "The accepted proposal could not be found." });

        var paidBefore = job.ProjectPayments.Where(payment => payment.PaymentStatus == PaymentStatus.Successful)
            .Sum(payment => payment.Amount);
        var amountDue = decimal.Round(Math.Max(0m, agreedAmount.Value - paidBefore), 2, MidpointRounding.AwayFromZero);
        if (amountDue <= 0m) return Conflict(new { message = "The agreed project amount has already been paid." });

        var payment = job.ProjectPayments.SingleOrDefault(item => item.ProjectMilestoneId == null);
        string? oldReceiptToDelete = null;
        if (payment is not null && payment.PaymentStatus == PaymentStatus.Pending)
        {
            if (payment.PaymentMethod != PaymentMethod.PayPal)
                return Conflict(new { message = "A previous manual payment is still awaiting administrator verification." });
            if (!string.IsNullOrWhiteSpace(payment.PayPalOrderId))
                return Ok(new { id = payment.PayPalOrderId });
        }
        else if (payment is null)
        {
            payment = new ProjectPayment
            {
                JobRequestId = job.JobRequestId,
                ProjectMilestoneId = null,
                CustomerId = job.CustomerId,
                FreelancerId = job.HiredFreelancerId!.Value,
                Amount = amountDue,
                PaymentMethod = PaymentMethod.PayPal,
                PaymentStatus = PaymentStatus.Pending,
                AttemptNumber = 1,
                CurrencyCode = paypal.Currency,
                TransactionReference = "PayPal checkout created"
            };
            db.ProjectPayments.Add(payment);
        }
        else if (payment.PaymentStatus == PaymentStatus.Failed)
        {
            oldReceiptToDelete = payment.ManualReceiptStorageName;
            payment.AttemptNumber++;
            payment.Amount = amountDue;
            payment.PaymentMethod = PaymentMethod.PayPal;
            payment.ManualReceiptStorageName = null;
            payment.ManualReceiptFileName = null;
            payment.PaymentStatus = PaymentStatus.Pending;
            payment.CurrencyCode = paypal.Currency;
            payment.TransactionReference = "PayPal checkout created";
            payment.PayPalOrderId = null;
            payment.PayPalCaptureId = null;
            payment.VerifiedAtUtc = null;
            payment.VerifiedByAdminId = null;
            payment.PlatformCommission = null;
            payment.FreelancerNetAmount = null;
            payment.PayPalPayoutBatchId = null;
            payment.PayPalPayoutItemId = null;
            payment.PayPalSenderBatchId = null;
            payment.PayPalReceiverEmail = null;
            payment.PayoutStatus = null;
            payment.PayoutSubmittedAtUtc = null;
            payment.PayoutCompletedAtUtc = null;
            payment.PayoutFailureReason = null;
        }
        else
        {
            return Conflict(new { message = "A project payment has already been completed or submitted." });
        }

        job.PaymentPlan = ProjectPaymentPlan.FullProject;
        await db.SaveChangesAsync(token);
        if (payment.PaymentStatus == PaymentStatus.Pending && payment.PaymentMethod == PaymentMethod.PayPal
            && !string.IsNullOrWhiteSpace(oldReceiptToDelete))
            privateFiles.DeleteStored(oldReceiptToDelete);

        try
        {
            var order = await paypal.CreateOrderAsync(payment.ProjectPaymentId, payment.AttemptNumber,
                payment.Amount, job.Title, token);
            payment.PayPalOrderId = order.OrderId;
            payment.TransactionReference = $"PayPal order {order.OrderId}";
            await db.SaveChangesAsync(token);
            return Ok(new { id = order.OrderId });
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            logger.LogError(exception, "Could not create PayPal order for project payment {PaymentId}.", payment.ProjectPaymentId);
            payment.PaymentStatus = PaymentStatus.Failed;
            payment.TransactionReference = "PayPal order creation failed";
            await db.SaveChangesAsync(token);
            return StatusCode(502, new { message = "PayPal could not create the checkout. Please check the Sandbox configuration and try again." });
        }
    }

    /// <summary>Captures the approved order and calculates the commission on the server.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CapturePayPalOrder(int jobRequestId, string orderId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        if (string.IsNullOrWhiteSpace(orderId) || orderId.Length > 80) return BadRequest(new { message = "Invalid PayPal order ID." });

        var job = await db.JobRequests.Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled, token);
        if (job is null) return NotFound();
        if (!await ProjectContractWorkflow.CanViewPaymentsAsync(db, jobRequestId, token))
            return Conflict(new { message = "Both parties must accept the latest project contract before payment can proceed." });

        var payment = job.ProjectPayments.SingleOrDefault(item => item.ProjectMilestoneId == null
            && item.PaymentMethod == PaymentMethod.PayPal
            && item.PayPalOrderId == orderId);
        if (payment is null) return NotFound(new { message = "This PayPal order does not belong to this project." });

        if (payment.PaymentStatus == PaymentStatus.Successful)
            return Ok(new { success = true, payoutStatus = payment.PayoutStatus?.ToString() ?? "AwaitingApproval" });
        if (payment.PaymentStatus != PaymentStatus.Pending)
            return Conflict(new { message = "This PayPal payment is no longer pending." });

        try
        {
            var capture = await paypal.CaptureOrderAsync(orderId, payment.ProjectPaymentId, payment.Amount, token);
            if (!string.Equals(capture.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                return Conflict(new { message = "PayPal has not completed the payment yet." });

            var commissionPercent = paypalOptions.Value.PlatformCommissionPercent;
            if (commissionPercent is < 0m or > 100m)
                throw new InvalidOperationException("The FMS platform commission configuration is invalid.");

            var commission = decimal.Round(payment.Amount * commissionPercent / 100m, 2, MidpointRounding.AwayFromZero);
            payment.PaymentStatus = PaymentStatus.Successful;
            payment.VerifiedAtUtc = DateTime.UtcNow;
            payment.VerifiedByAdminId = null; // PayPal capture ID is the successful verification evidence.
            payment.PayPalCaptureId = capture.CaptureId;
            payment.CurrencyCode = capture.Currency;
            payment.TransactionReference = $"PayPal capture {capture.CaptureId}";
            payment.PlatformCommission = commission;
            payment.FreelancerNetAmount = payment.Amount - commission;
            payment.PayPalReceiverEmail = await db.FreelancerProfiles.AsNoTracking()
                .Where(profile => profile.FreelancerId == payment.FreelancerId)
                .Select(profile => profile.PayPalPayoutEmail)
                .SingleOrDefaultAsync(token);
            payment.PayoutStatus = PayoutStatus.AwaitingApproval;
            await db.SaveChangesAsync(token);

            await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
            await db.SaveChangesAsync(token);

            return Ok(new
            {
                success = true,
                amount = payment.Amount.ToString("0.00", CultureInfo.InvariantCulture),
                commission = commission.ToString("0.00", CultureInfo.InvariantCulture),
                freelancerNet = payment.FreelancerNetAmount?.ToString("0.00", CultureInfo.InvariantCulture),
                payoutStatus = payment.PayoutStatus?.ToString() ?? "AwaitingApproval"
            });
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            logger.LogError(exception, "PayPal capture failed for project payment {PaymentId}.", payment.ProjectPaymentId);
            return StatusCode(502, new { message = "PayPal could not confirm this payment. Check your Sandbox account and try again. Do not submit another payment unless FMS shows the previous attempt as failed." });
        }
    }

    /// <summary>PayPal calls this public endpoint. Events are processed only after PayPal signature verification.</summary>
    [AllowAnonymous]
    [HttpPost]
    [IgnoreAntiforgeryToken]
    [RequestSizeLimit(256 * 1024)]
    public async Task<IActionResult> PayPalWebhook(CancellationToken token)
    {
        if (!paypal.IsConfigured || string.IsNullOrWhiteSpace(paypalOptions.Value.WebhookId))
            return StatusCode(503);

        using var reader = new StreamReader(Request.Body);
        var rawBody = await reader.ReadToEndAsync(token);
        if (string.IsNullOrWhiteSpace(rawBody)) return BadRequest();

        try
        {
            using var document = JsonDocument.Parse(rawBody);
            var root = document.RootElement;
            if (!await paypal.VerifyWebhookAsync(root, Request.Headers, token))
                return Unauthorized();

            var eventType = root.TryGetProperty("event_type", out var typeElement) ? typeElement.GetString() : null;
            var resource = root.TryGetProperty("resource", out var resourceElement) ? resourceElement : default;
            if (string.IsNullOrWhiteSpace(eventType) || resource.ValueKind != JsonValueKind.Object)
                return Ok();

            if (eventType == "PAYMENT.CAPTURE.COMPLETED")
            {
                var captureId = GetString(resource, "id");
                var orderId = GetNestedString(resource, "supplementary_data", "related_ids", "order_id");
                var payment = await db.ProjectPayments.SingleOrDefaultAsync(item =>
                    (captureId != null && item.PayPalCaptureId == captureId)
                    || (orderId != null && item.PayPalOrderId == orderId), token);
                if (payment is not null && payment.PaymentMethod == PaymentMethod.PayPal
                    && payment.ProjectMilestoneId is null
                    && payment.PaymentStatus == PaymentStatus.Pending
                    && captureId is not null
                    && orderId == payment.PayPalOrderId)
                {
                    var captureValue = GetNestedString(resource, "amount", "value");
                    var captureCurrency = GetNestedString(resource, "amount", "currency_code");
                    var commissionPercent = paypalOptions.Value.PlatformCommissionPercent;
                    if (!decimal.TryParse(captureValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var capturedAmount)
                        || capturedAmount != payment.Amount
                        || !string.Equals(captureCurrency, payment.CurrencyCode ?? paypal.Currency, StringComparison.OrdinalIgnoreCase)
                        || commissionPercent is < 0m or > 100m)
                    {
                        logger.LogWarning("Ignoring PayPal capture webhook {CaptureId}: amount/currency/configuration did not match FMS payment {PaymentId}.", captureId, payment.ProjectPaymentId);
                        return BadRequest();
                    }

                    payment.PayPalCaptureId = captureId;
                    payment.PaymentStatus = PaymentStatus.Successful;
                    payment.VerifiedAtUtc = DateTime.UtcNow;
                    payment.TransactionReference = $"PayPal capture {captureId}";
                    var commission = decimal.Round(payment.Amount * commissionPercent / 100m, 2, MidpointRounding.AwayFromZero);
                    payment.PlatformCommission = commission;
                    payment.FreelancerNetAmount = payment.Amount - commission;
                    payment.CurrencyCode = captureCurrency!;
                    payment.PayPalReceiverEmail = await db.FreelancerProfiles.AsNoTracking()
                        .Where(profile => profile.FreelancerId == payment.FreelancerId)
                        .Select(profile => profile.PayPalPayoutEmail).SingleOrDefaultAsync(token);
                    payment.PayoutStatus = PayoutStatus.AwaitingApproval;
                    await db.SaveChangesAsync(token);
                    await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
                }
            }
            else if (eventType.StartsWith("PAYMENT.PAYOUTSBATCH.", StringComparison.Ordinal)
                || eventType.StartsWith("PAYMENT.PAYOUTS-ITEM.", StringComparison.Ordinal))
            {
                var batchId = GetString(resource, "payout_batch_id")
                    ?? GetNestedString(resource, "batch_header", "payout_batch_id");
                var itemId = GetString(resource, "payout_item_id")
                    ?? GetNestedString(resource, "payout_item", "payout_item_id");
                var payment = await db.ProjectPayments.SingleOrDefaultAsync(item =>
                    (batchId != null && item.PayPalPayoutBatchId == batchId)
                    || (itemId != null && item.PayPalPayoutItemId == itemId), token);
                if (payment is not null)
                {
                    if (eventType == "PAYMENT.PAYOUTSBATCH.SUCCESS")
                    {
                        // Batch success does not guarantee this individual payout item
                        // succeeded. Re-query PayPal and use its transaction_status.
                        await payouts.RefreshExistingPayoutAsync(payment, token);
                    }
                    else if (eventType.EndsWith(".SUCCEEDED", StringComparison.Ordinal))
                    {
                        payment.PayoutStatus = PayoutStatus.Paid;
                        payment.PayoutCompletedAtUtc = DateTime.UtcNow;
                        payment.PayoutFailureReason = null;
                        await db.SaveChangesAsync(token);
                    }
                    else if (eventType.EndsWith(".RETURNED", StringComparison.Ordinal)
                        || eventType.EndsWith(".REFUNDED", StringComparison.Ordinal))
                    {
                        payment.PayoutStatus = PayoutStatus.Returned;
                        payment.PayoutFailureReason = "PayPal returned this payout. Review the recipient details before retrying.";
                    }
                    else if (eventType.EndsWith(".DENIED", StringComparison.Ordinal)
                        || eventType.EndsWith(".FAILED", StringComparison.Ordinal)
                        || eventType.EndsWith(".CANCELED", StringComparison.Ordinal))
                    {
                        payment.PayoutStatus = PayoutStatus.Failed;
                        payment.PayoutFailureReason = "PayPal did not complete this payout. Review the payout details before retrying.";
                    }
                    else
                    {
                        // UNCLAIMED, HELD and BLOCKED are not safe to resend; PayPal may still
                        // hold or return the original amount, so keep them in processing.
                        payment.PayoutStatus = PayoutStatus.Processing;
                        payment.PayoutFailureReason = "PayPal is holding or waiting for the recipient to claim this payout.";
                    }
                    if (eventType != "PAYMENT.PAYOUTSBATCH.SUCCESS"
                        && !eventType.EndsWith(".SUCCEEDED", StringComparison.Ordinal))
                    {
                        await db.SaveChangesAsync(token);
                    }
                }
            }

            return Ok();
        }
        catch (JsonException)
        {
            return BadRequest();
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or TaskCanceledException or JsonException)
        {
            logger.LogError(exception, "PayPal webhook processing failed.");
            return StatusCode(500);
        }
    }

    private static async Task<bool> HasValidReceiptSignatureAsync(IFormFile upload, string extension, CancellationToken token)
    {
        await using var stream = upload.OpenReadStream();
        var header = new byte[12];
        var read = await stream.ReadAsync(header.AsMemory(), token);
        return ReceiptHeaderMatches(header, read, extension);
    }

    private static bool ReceiptHeaderMatches(byte[] header, int read, string extension)
    {
        var bytes = header.AsSpan(0, read);
        return extension switch
        {
            ".pdf" => bytes.Length >= 5 && bytes[..5].SequenceEqual("%PDF-"u8),
            ".png" => bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            ".jpg" or ".jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".webp" => bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }

    private async Task<decimal?> AcceptedContractAmountAsync(int jobRequestId, int freelancerId, CancellationToken token)
    {
        var contractAmount = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => (decimal?)contract.AgreedAmount)
            .FirstOrDefaultAsync(token);
        if (contractAmount.HasValue) return contractAmount;
        return await db.JobProposals
            .Where(proposal => proposal.JobRequestId == jobRequestId && proposal.FreelancerId == freelancerId)
            .Select(proposal => (decimal?)proposal.BidAmount)
            .SingleOrDefaultAsync(token);
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string? GetNestedString(JsonElement element, string parent, string child, string? grandchild = null)
    {
        if (!element.TryGetProperty(parent, out var nested)) return null;
        if (grandchild is null) return GetString(nested, child);
        return nested.TryGetProperty(child, out var deeper) ? GetString(deeper, grandchild) : null;
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
