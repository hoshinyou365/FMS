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
        if (!await ProjectContractWorkflow.CanViewPaymentsAsync(db, job.JobRequestId))
            return RedirectToAction("Workspace", "Jobs", new { id });

        var acceptedBid = await AcceptedBidAsync(job.JobRequestId, job.HiredFreelancerId!.Value);
        if (!acceptedBid.HasValue)
        {
            return Conflict("The accepted proposal could not be found.");
        }

        var usesJobDetails = !job.Milestones.Any(s => s.Status != MilestoneStatus.Cancelled)
            && await db.JobDetails.AnyAsync(details => details.JobRequestId == job.JobRequestId);
        var latestProgress = usesJobDetails
            ? await LatestSubmittedProgressAsync(job.JobRequestId)
            : null;
        var canRecord = await ProjectContractWorkflow.IsProjectReadyAsync(db, id)
            && (usesJobDetails ? job.FinalSubmittedAtUtc.HasValue && latestProgress == 100
                : job.Milestones.Any(s => s.Status == MilestoneStatus.Completed));
        var page = BuildViewModel(job, acceptedBid.Value, usesJobDetails, latestProgress);
        var contract = await db.ProjectContracts.Where(c => c.JobRequestId == id)
            .OrderByDescending(c => c.Version).Select(c => new { c.ProjectContractId, c.PaymentMethod }).FirstOrDefaultAsync();
        page.ContractId = contract?.ProjectContractId;
        page.AgreedMethod = Enum.TryParse<PaymentMethod>(contract?.PaymentMethod, out var method) ? method : null;
        page.CanRecord = canRecord;
        return View("Project", page);
    }

    internal static async Task<bool> CanRecordPaymentAsync(DB db, JobRequest job)
    {
        var steps = db.ProjectMilestones.Where(s => s.JobRequestId == job.JobRequestId && s.Status != MilestoneStatus.Cancelled);
        if (await steps.AnyAsync())
            return await steps.AnyAsync(s => s.Status == MilestoneStatus.Completed);
        return job.FinalSubmittedAtUtc.HasValue && await db.ProgressUpdates
            .Where(u => u.JobDetails.JobRequestId == job.JobRequestId && u.Status == ProgressUpdateStatus.Submitted)
            .OrderByDescending(u => u.SubmittedAtUtc).Select(u => (int?)u.ProgressPercentage).FirstOrDefaultAsync() == 100;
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
            ViewData["Checkout"] = model;
            return await Project(model.JobRequestId);
        }

        await using var transaction = await ProjectWrite.BeginAsync(db, model.JobRequestId);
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId))
            return RedirectToAction("Workspace", "Jobs", new { id = job.JobRequestId });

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

        var usesJobDetails = !job.Milestones.Any(s => s.Status != MilestoneStatus.Cancelled)
            && await db.JobDetails.AnyAsync(details => details.JobRequestId == job.JobRequestId);
        var latestProgress = usesJobDetails
            ? await LatestSubmittedProgressAsync(job.JobRequestId)
            : null;
        if (usesJobDetails)
        {
            var expectedPlan = job.PaymentPlan == ProjectPaymentPlan.PerMilestone
                ? ProjectPaymentPlan.PerMilestone
                : ProjectPaymentPlan.FullProject;
            if (model.PaymentPlan != expectedPlan)
                return BadRequest("The selected payment plan is locked and cannot be changed.");
            if (expectedPlan == ProjectPaymentPlan.FullProject && model.ProjectMilestoneId.HasValue)
                return BadRequest("A full-project payment cannot be linked to a job step.");
            if (!job.FinalSubmittedAtUtc.HasValue || latestProgress != 100)
                return BadRequest("The freelancer must submit the completed project at 100% before payment.");
        }
        var completedMilestones = job.Milestones
            .Where(milestone => milestone.Status == MilestoneStatus.Completed)
            .ToList();
        if ((!usesJobDetails || job.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            && completedMilestones.Count == 0)
            return BadRequest("A completed job step is required before payment.");

        if (model.PaymentPlan == ProjectPaymentPlan.FullProject && model.ProjectMilestoneId.HasValue ||
            model.PaymentPlan == ProjectPaymentPlan.PerMilestone && !completedMilestones.Any(m => m.ProjectMilestoneId == model.ProjectMilestoneId))
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        if (job.ProjectPayments.Any(p => p.ProjectMilestoneId == model.ProjectMilestoneId && p.PaymentStatus != PaymentStatus.Failed))
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });

        if (model.PaymentPlan == ProjectPaymentPlan.PerMilestone)
        {
            var payableMilestones = job.Milestones
                .Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
                .ToList();
            if (payableMilestones.Any(milestone => !milestone.PaymentAmount.HasValue)
                || payableMilestones.Sum(milestone => milestone.PaymentAmount!.Value) != acceptedBid.Value)
            {
                TempData["PaymentNotice"] =
                    $"Set every active job-step amount so the total equals the accepted proposal ({acceptedBid.Value:C}) before paying by step.";
                return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
            }
        }

        var paymentSchedule = ProjectContractWorkflow.BuildPaymentSchedule(
            model.PaymentPlan,
            job.Milestones,
            acceptedBid.Value);
        var currentContract = await db.ProjectContracts
            .Where(contract => contract.JobRequestId == job.JobRequestId)
            .OrderByDescending(contract => contract.Version)
            .FirstOrDefaultAsync();
        if (currentContract?.ProjectContractId != model.ContractId)
        {
            TempData["PaymentNotice"] = "The payment agreement changed. Review the current terms before recording payment.";
            return RedirectToAction(nameof(Project), new { id = job.JobRequestId });
        }
        if (currentContract is not null
            && (currentContract.PaymentMethod != model.PaymentMethod.ToString()
                || currentContract.PaymentSchedule != paymentSchedule))
        {
            var revisedContract = await ProjectContractWorkflow.CreateAmendmentAsync(
                db,
                job.JobRequestId,
                userId,
                $"Recorded the {model.PaymentPlan} payment plan and {model.PaymentMethod} payment method.",
                model.PaymentMethod.ToString(),
                paymentSchedule);
            if (revisedContract is null)
                return Conflict("The current project contract could not be found.");

            await db.SaveChangesAsync();
            await notifications.AddToUsersAsync(
                [revisedContract.ClientId, revisedContract.FreelancerId],
                NotificationType.ProjectStatus,
                "Payment terms require contract acceptance",
                $"The payment plan and method were added to contract version {revisedContract.Version} for “{revisedContract.ProjectTitle}”. Both parties must accept it before payment can be submitted.",
                $"contract:payment-amendment:{revisedContract.ProjectContractId}",
                projectId: revisedContract.JobRequestId);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            TempData["ContractNotice"] = $"Payment details were added to contract version {revisedContract.Version}. Both parties must accept it before payment can be submitted.";
            return RedirectToAction("Details", "Contracts", new { id = revisedContract.ProjectContractId });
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
                return BadRequest("Choose a completed job step to pay.");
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

    private static ProjectPaymentPageViewModel BuildViewModel(
        JobRequest job,
        decimal acceptedBid,
        bool usesJobDetails,
        int? latestProgress)
    {
        return new ProjectPaymentPageViewModel
        {
            Job = job,
            AcceptedBidAmount = acceptedBid,
            Payments = job.ProjectPayments.OrderByDescending(payment => payment.PaymentDateUtc).ToList(),
            UsesJobDetails = usesJobDetails,
            LatestProgressPercentage = latestProgress
        };
    }

    private async Task<int?> LatestSubmittedProgressAsync(int jobRequestId) =>
        await db.ProgressUpdates
            .Where(update => update.JobDetails.JobRequestId == jobRequestId
                && update.Status == ProgressUpdateStatus.Submitted)
            .OrderByDescending(update => update.SubmittedAtUtc)
            .Select(update => (int?)update.ProgressPercentage)
            .FirstOrDefaultAsync();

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
