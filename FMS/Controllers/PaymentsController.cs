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
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .AsNoTracking()
            .Include(item => item.Milestones)
            .Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item =>
                item.JobRequestId == id
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue);
        if (job is null)
        {
            return NotFound();
        }

        var acceptedBid = await AcceptedBidAsync(job.JobRequestId, job.HiredFreelancerId!.Value);
        if (!acceptedBid.HasValue)
        {
            return Conflict("The accepted proposal could not be found.");
        }

        if (!job.Milestones.Any(milestone => milestone.Status == MilestoneStatus.Completed))
        {
            return BadRequest("A completed milestone is required before payment.");
        }

        return View(BuildViewModel(job, acceptedBid.Value));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Checkout(ProjectPaymentCheckoutModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        if (!ModelState.IsValid
            || !Enum.IsDefined(model.PaymentPlan)
            || !Enum.IsDefined(model.PaymentMethod))
        {
            return BadRequest(ModelState);
        }

        var job = await db.JobRequests
            .Include(item => item.Milestones)
            .Include(item => item.ProjectPayments)
            .SingleOrDefaultAsync(item =>
                item.JobRequestId == model.JobRequestId
                && item.CustomerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.HiredFreelancerId.HasValue);
        if (job is null)
        {
            return NotFound();
        }

        if (job.PaymentPlan.HasValue && job.PaymentPlan.Value != model.PaymentPlan)
        {
            return BadRequest("The payment plan is locked because a payment attempt has already been made.");
        }

        var freelancerId = job.HiredFreelancerId!.Value;
        var acceptedBid = await AcceptedBidAsync(job.JobRequestId, freelancerId);
        if (!acceptedBid.HasValue)
        {
            return Conflict("The accepted proposal could not be found.");
        }

        var completedMilestones = job.Milestones
            .Where(milestone => milestone.Status == MilestoneStatus.Completed)
            .ToList();
        if (completedMilestones.Count == 0)
        {
            return BadRequest("A completed milestone is required before payment.");
        }

        if (model.PaymentPlan == ProjectPaymentPlan.PerMilestone)
        {
            var payableMilestones = job.Milestones
                .Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
                .ToList();
            if (payableMilestones.Any(milestone => !milestone.PaymentAmount.HasValue)
                || payableMilestones.Sum(milestone => milestone.PaymentAmount!.Value) != acceptedBid.Value)
            {
                TempData["PaymentNotice"] =
                    $"Set every active milestone amount so the total equals the accepted proposal ({acceptedBid.Value:C}) before paying by milestone.";
                return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
            }
        }

        var paymentsToSubmit = new List<ProjectPayment>();
        if (model.PaymentPlan == ProjectPaymentPlan.FullProject)
        {
            var payment = job.ProjectPayments.SingleOrDefault(item => item.ProjectMilestoneId is null);
            if (payment is null)
            {
                payment = NewProjectPayment(job, acceptedBid.Value, model, milestoneId: null);
                db.ProjectPayments.Add(payment);
                paymentsToSubmit.Add(payment);
            }
            else if (payment.PaymentStatus == PaymentStatus.Failed)
            {
                Retry(payment, model);
                paymentsToSubmit.Add(payment);
            }
            else
            {
                return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
            }
        }
        else
        {
            if (model.ProjectMilestoneId is not int milestoneId)
            {
                return BadRequest("Choose a completed milestone to pay.");
            }

            var milestone = completedMilestones.SingleOrDefault(item => item.ProjectMilestoneId == milestoneId);
            if (milestone is null)
            {
                return NotFound();
            }

            var payment = job.ProjectPayments.SingleOrDefault(item =>
                item.ProjectMilestoneId == milestone.ProjectMilestoneId);
            if (payment is null)
            {
                payment = NewProjectPayment(job, milestone.PaymentAmount!.Value, model, milestone.ProjectMilestoneId);
                db.ProjectPayments.Add(payment);
                paymentsToSubmit.Add(payment);
            }
            else if (payment.PaymentStatus == PaymentStatus.Failed)
            {
                Retry(payment, model);
                paymentsToSubmit.Add(payment);
            }
            else
            {
                return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
            }
        }

        job.PaymentPlan = model.PaymentPlan;
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.SaveChangesAsync();
        foreach (var payment in paymentsToSubmit)
        {
            await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        }
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["PaymentNotice"] = "Payment recorded as pending. An administrator must verify the off-platform transaction before work can be approved.";
        return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
    }

    private async Task<decimal?> AcceptedBidAsync(int jobRequestId, int freelancerId) =>
        await db.JobProposals
            .Where(proposal =>
                proposal.JobRequestId == jobRequestId
                && proposal.FreelancerId == freelancerId)
            .Select(proposal => (decimal?)proposal.BidAmount)
            .SingleOrDefaultAsync();

    private static ProjectPaymentPageViewModel BuildViewModel(JobRequest job, decimal acceptedBid)
    {
        return new ProjectPaymentPageViewModel
        {
            Job = job,
            AcceptedBidAmount = acceptedBid,
            Payments = job.ProjectPayments.OrderByDescending(payment => payment.PaymentDateUtc).ToList()
        };
    }

    private static ProjectPayment NewProjectPayment(
        JobRequest job,
        decimal amount,
        ProjectPaymentCheckoutModel model,
        int? milestoneId) =>
        new()
        {
            JobRequestId = job.JobRequestId,
            ProjectMilestoneId = milestoneId,
            CustomerId = job.CustomerId,
            FreelancerId = job.HiredFreelancerId!.Value,
            Amount = amount,
            PaymentMethod = model.PaymentMethod,
            PaymentStatus = PaymentStatus.Pending,
            TransactionReference = model.TransactionReference.Trim(),
            PaymentDateUtc = DateTime.UtcNow
        };

    private static void Retry(ProjectPayment payment, ProjectPaymentCheckoutModel model)
    {
        payment.AttemptNumber++;
        payment.PaymentStatus = PaymentStatus.Pending;
        payment.PaymentMethod = model.PaymentMethod;
        payment.TransactionReference = model.TransactionReference.Trim();
        payment.PaymentDateUtc = DateTime.UtcNow;
        payment.VerifiedAtUtc = null;
        payment.VerifiedByAdminId = null;
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
