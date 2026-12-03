using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Customer))]
public sealed class PaymentsController(DB db, NotificationService notifications) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Project(int id)
    {
        if (!TryGetUserId(out var userId)) return Forbid();

        var job = await db.JobRequests.AsNoTracking()
            .Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item => item.JobRequestId == id
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue);
        if (job is null) return NotFound();
        if (!await ProjectContractWorkflow.CanViewPaymentsAsync(db, job.JobRequestId))
            return Conflict("Both parties must accept the project contract before payment can proceed.");

        var acceptedBid = await AcceptedBidAsync(job.JobRequestId, job.HiredFreelancerId!.Value);
        if (!acceptedBid.HasValue) return Conflict("The accepted proposal could not be found.");
        if (!job.FinalSubmittedAtUtc.HasValue)
            return BadRequest("The freelancer must submit the completed project before payment.");

        var latestProgress = await LatestSubmittedProgressAsync(job.JobRequestId);
        var hasJobDetails = await db.JobDetails.AnyAsync(details => details.JobRequestId == job.JobRequestId);
        if (hasJobDetails && latestProgress != 100)
            return BadRequest("The freelancer must submit the completed project at 100% before payment.");
        if (!job.ProjectApprovedAtUtc.HasValue)
            return BadRequest("Please approve the final project before making payment.");

        return View(BuildViewModel(job, acceptedBid.Value, latestProgress));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Checkout(ProjectPaymentCheckoutModel model)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        model.TransactionReference = model.TransactionReference?.Trim() ?? string.Empty;
        if (model.TransactionReference.Length < 3)
            ModelState.AddModelError(nameof(model.TransactionReference), "Enter a transaction reference with at least 3 characters.");
        if (!Enum.IsDefined(model.PaymentMethod))
            ModelState.AddModelError(nameof(model.PaymentMethod), "Select a valid payment method.");

        var job = await db.JobRequests
            .Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue);
        if (job is null) return NotFound();
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId))
            return Conflict("Both parties must accept the project contract before payment can proceed.");
        if (!job.FinalSubmittedAtUtc.HasValue || !job.ProjectApprovedAtUtc.HasValue)
            return Conflict("The freelancer must submit the final project and the client must approve it before payment.");

        var latestProgress = await LatestSubmittedProgressAsync(job.JobRequestId);
        var hasJobDetails = await db.JobDetails.AnyAsync(details => details.JobRequestId == job.JobRequestId);
        if (hasJobDetails && latestProgress != 100)
            return Conflict("The final project must be submitted at 100% before payment.");

        var acceptedBid = await AcceptedBidAsync(job.JobRequestId, job.HiredFreelancerId!.Value);
        if (!acceptedBid.HasValue) return Conflict("The accepted proposal could not be found.");
        if (!ModelState.IsValid)
        {
            return View("Project", BuildViewModel(job, acceptedBid.Value, latestProgress));
        }

        // A pending transfer must be verified or rejected before another submission is allowed.
        if (job.ProjectPayments.Any(payment => payment.PaymentStatus == PaymentStatus.Pending))
        {
            TempData["PaymentNotice"] = "Your payment is awaiting administrator verification. You do not need to submit it again.";
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        }

        // Count verified legacy step payments toward the agreed total so existing projects are not charged twice.
        var alreadyVerified = job.ProjectPayments
            .Where(payment => payment.PaymentStatus == PaymentStatus.Successful)
            .Sum(payment => payment.Amount);
        var amountDue = Math.Max(0m, acceptedBid.Value - alreadyVerified);
        if (amountDue <= 0m)
        {
            TempData["PaymentNotice"] = "The agreed project amount has already been paid and verified.";
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        }

        var payment = job.ProjectPayments.SingleOrDefault(item => item.ProjectMilestoneId == null);
        if (payment is null)
        {
            payment = new ProjectPayment
            {
                JobRequestId = job.JobRequestId,
                ProjectMilestoneId = null,
                CustomerId = job.CustomerId,
                FreelancerId = job.HiredFreelancerId!.Value,
                Amount = amountDue,
                PaymentMethod = model.PaymentMethod,
                PaymentStatus = PaymentStatus.Pending,
                TransactionReference = model.TransactionReference,
                PaymentDateUtc = DateTime.UtcNow
            };
            db.ProjectPayments.Add(payment);
        }
        else if (payment.PaymentStatus == PaymentStatus.Failed)
        {
            payment.AttemptNumber++;
            payment.Amount = amountDue;
            payment.PaymentStatus = PaymentStatus.Pending;
            payment.PaymentMethod = model.PaymentMethod;
            payment.TransactionReference = model.TransactionReference.Trim();
            payment.PaymentDateUtc = DateTime.UtcNow;
            payment.VerifiedAtUtc = null;
            payment.VerifiedByAdminId = null;
        }
        else
        {
            TempData["PaymentNotice"] = "A full-project payment has already been submitted.";
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        }

        // The payment method is a payment record, not a contract amendment.
        job.PaymentPlan = ProjectPaymentPlan.FullProject;
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();

        TempData["PaymentNotice"] = "Payment submitted successfully and is pending administrator verification.";
        return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
    }

    private async Task<decimal?> AcceptedBidAsync(int jobRequestId, int freelancerId) =>
        await db.JobProposals
            .Where(proposal => proposal.JobRequestId == jobRequestId && proposal.FreelancerId == freelancerId)
            .Select(proposal => (decimal?)proposal.BidAmount)
            .SingleOrDefaultAsync();

    private async Task<int?> LatestSubmittedProgressAsync(int jobRequestId) =>
        await db.ProgressUpdates
            .Where(update => update.JobDetails.JobRequestId == jobRequestId
                && update.Status == ProgressUpdateStatus.Submitted)
            .OrderByDescending(update => update.SubmittedAtUtc)
            .Select(update => (int?)update.ProgressPercentage)
            .FirstOrDefaultAsync();

    private static ProjectPaymentPageViewModel BuildViewModel(JobRequest job, decimal acceptedBid, int? latestProgress)
    {
        var verifiedTotal = job.ProjectPayments
            .Where(payment => payment.PaymentStatus == PaymentStatus.Successful)
            .Sum(payment => payment.Amount);
        return new ProjectPaymentPageViewModel
        {
            Job = job,
            AcceptedBidAmount = acceptedBid,
            AmountDue = Math.Max(0m, acceptedBid - verifiedTotal),
            Payments = job.ProjectPayments.OrderByDescending(payment => payment.PaymentDateUtc).ToList(),
            LatestProgressPercentage = latestProgress
        };
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
