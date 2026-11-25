using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
public sealed class JobsController(DB db, NotificationService notifications) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var isCustomer = User.IsInRole(nameof(UserRole.Customer));
        var jobs = isCustomer
            ? await db.JobRequests
                .Where(job => job.CustomerId == userId)
                .Include(job => job.Proposals)
                .OrderByDescending(job => job.CreatedAtUtc)
                .ToListAsync()
            : await db.JobRequests
                .Where(job => job.Status == JobRequestStatus.Open)
                .Include(job => job.CustomerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(job => job.CreatedAtUtc)
                .ToListAsync();

        return View(new JobBoardViewModel { IsCustomer = isCustomer, Jobs = jobs });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        return View(new JobRequestFormModel { Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync() });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(JobRequestFormModel model)
    {
        if (model.CategoryId.HasValue && !await db.Categories.AnyAsync(category => category.CategoryId == model.CategoryId))
            ModelState.AddModelError(nameof(model.CategoryId), "Choose an existing category.");
        if (model.DeadlineUtc.HasValue
            && model.DeadlineUtc.Value.Date < DateTime.UtcNow.Date)
        {
            ModelState.AddModelError(nameof(model.DeadlineUtc), "The deadline cannot be in the past.");
        }

        if (!ModelState.IsValid)
        {
            model.Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync();
            return View(model);
        }

        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var customerProfile = await db.CustomerProfiles.FindAsync(userId);
        if (customerProfile is null)
        {
            customerProfile = new CustomerProfile { CustomerId = userId };
            db.CustomerProfiles.Add(customerProfile);
        }

        var job = new JobRequest
        {
            CustomerId = userId,
            Title = model.Title.Trim(),
            Description = model.Description.Trim(),
            Budget = model.Budget,
            DeadlineUtc = model.DeadlineUtc,
            Status = JobRequestStatus.Open
        };
        RecommendationCriteria.Apply(model, job);
        db.JobRequests.Add(job);

        await db.SaveChangesAsync();
        var freelancerIds = await db.Users
            .Where(user => user.Role == UserRole.Freelancer && user.AccountStatus == AccountStatus.Active)
            .Select(user => user.Id)
            .ToListAsync();
        await notifications.AddToUsersAsync(
            freelancerIds,
            NotificationType.ProjectRequest,
            "New project request",
            $"A new project request, “{job.Title}”, is available.",
            $"job-request:created:{job.JobRequestId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction("Index", "Recommendations", new { id = job.JobRequestId });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .Include(item => item.CustomerProfile)
                .ThenInclude(profile => profile.User)
            .FirstOrDefaultAsync(item => item.JobRequestId == id);
        if (job is null)
        {
            return NotFound();
        }

        var isOwner = User.IsInRole(nameof(UserRole.Customer)) && job.CustomerId == userId;
        if (User.IsInRole(nameof(UserRole.Customer)) && !isOwner)
        {
            return NotFound();
        }

        var existingProposal = User.IsInRole(nameof(UserRole.Freelancer))
            ? await db.JobProposals
                .SingleOrDefaultAsync(proposal =>
                    proposal.JobRequestId == id && proposal.FreelancerId == userId)
            : null;
        var isHiredFreelancer = job.HiredFreelancerId == userId;

        if (!isOwner && !isHiredFreelancer
            && job.Status != JobRequestStatus.Open && existingProposal is null)
        {
            return NotFound();
        }

        var model = await BuildDetailsModelAsync(job, isOwner, isHiredFreelancer, existingProposal);
        return View(model);
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public async Task<IActionResult> MyProposals()
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var proposals = await db.JobProposals
            .Where(proposal => proposal.FreelancerId == userId)
            .Include(proposal => proposal.JobRequest)
            .OrderByDescending(proposal => proposal.SubmittedAtUtc)
            .ToListAsync();

        return View(proposals);
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitProposal(JobProposalFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .Include(item => item.CustomerProfile)
                .ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId);
        if (job is null)
        {
            return NotFound();
        }

        if (job.Status != JobRequestStatus.Open || job.CustomerId == userId)
        {
            return BadRequest();
        }

        if (await db.JobProposals.AnyAsync(proposal =>
                proposal.JobRequestId == model.JobRequestId && proposal.FreelancerId == userId))
        {
            return Conflict();
        }

        if (!ModelState.IsValid)
        {
            var invalidModel = await BuildDetailsModelAsync(
                job,
                isOwner: false,
                isHiredFreelancer: false,
                existingProposal: null);
            invalidModel.ProposalForm = model;
            return View("Details", invalidModel);
        }

        var freelancerProfile = await db.FreelancerProfiles.FindAsync(userId);
        if (freelancerProfile is null)
        {
            freelancerProfile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(freelancerProfile);
        }

        db.JobProposals.Add(new JobProposal
        {
            JobRequestId = job.JobRequestId,
            FreelancerId = userId,
            CoverLetter = model.CoverLetter.Trim(),
            BidAmount = model.BidAmount,
            EstimatedDays = model.EstimatedDays
        });

        await db.SaveChangesAsync();
        var freelancerName = await db.Users
            .Where(user => user.Id == userId)
            .Select(user => user.FullName)
            .SingleAsync();
        await notifications.AddAsync(
            job.CustomerId,
            NotificationType.ProjectRequest,
            "New project proposal",
            $"{freelancerName} submitted a proposal for “{job.Title}”.",
            $"job-proposal:submitted:{model.JobRequestId}:{userId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Hire(int jobRequestId, int proposalId)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var proposal = await db.JobProposals
            .SingleOrDefaultAsync(item =>
                item.JobProposalId == proposalId
                && item.JobRequestId == jobRequestId);
        if (proposal is null)
        {
            return NotFound();
        }

        var updated = await db.JobRequests
            .Where(job => job.JobRequestId == jobRequestId
                && job.CustomerId == userId
                && job.Status == JobRequestStatus.Open
                && job.HiredFreelancerId == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(job => job.HiredFreelancerId, proposal.FreelancerId)
                .SetProperty(job => job.HiredAtUtc, DateTime.UtcNow)
                .SetProperty(job => job.Status, JobRequestStatus.Closed));

        if (updated == 0)
        {
            return Conflict();
        }

        var project = await db.JobRequests
            .Where(job => job.JobRequestId == jobRequestId)
            .Select(job => new { job.Title, job.CustomerId })
            .SingleAsync();
        var customerName = await db.Users
            .Where(user => user.Id == project.CustomerId)
            .Select(user => user.FullName)
            .SingleAsync();
        await notifications.AddAsync(
            proposal.FreelancerId,
            NotificationType.ProjectRequest,
            "Your proposal was accepted",
            $"{customerName} selected your proposal for “{project.Title}”.",
            $"job-proposal:accepted:{proposal.JobProposalId}",
            projectId: jobRequestId);
        var rejectedFreelancerIds = await db.JobProposals
            .Where(item => item.JobRequestId == jobRequestId && item.FreelancerId != proposal.FreelancerId)
            .Select(item => item.FreelancerId)
            .ToListAsync();
        await notifications.AddToUsersAsync(
            rejectedFreelancerIds,
            NotificationType.ProjectRequest,
            "Project proposal not selected",
            $"Another proposal was selected for “{project.Title}”.",
            $"job-proposal:not-selected:{jobRequestId}",
            projectId: jobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = jobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateMilestone(ProjectMilestoneFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .SingleOrDefaultAsync(item =>
                item.JobRequestId == model.JobRequestId
                && item.CustomerId == userId);
        if (job is null)
        {
            return NotFound();
        }

        if (job.HiredFreelancerId is null)
        {
            return BadRequest();
        }

        if (job.PaymentPlan.HasValue
            || await db.ProjectPayments.AnyAsync(payment => payment.JobRequestId == job.JobRequestId))
        {
            return BadRequest("Milestones cannot be added after the project payment plan is selected.");
        }

        if (model.DueDateUtc.HasValue
            && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date)
        {
            ModelState.AddModelError(nameof(model.DueDateUtc), "The due date cannot be in the past.");
        }

        var acceptedBid = await db.JobProposals
            .Where(proposal => proposal.JobRequestId == job.JobRequestId
                && proposal.FreelancerId == job.HiredFreelancerId)
            .Select(proposal => (decimal?)proposal.BidAmount)
            .SingleOrDefaultAsync();
        var existingMilestoneAmounts = await db.ProjectMilestones
            .Where(milestone => milestone.JobRequestId == job.JobRequestId
                && milestone.Status != MilestoneStatus.Cancelled)
            .SumAsync(milestone => milestone.PaymentAmount ?? 0m);
        if (model.PaymentAmount.HasValue
            && decimal.Round(model.PaymentAmount.Value, 2) != model.PaymentAmount.Value)
        {
            ModelState.AddModelError(nameof(model.PaymentAmount), "Use no more than two decimal places.");
        }

        if (model.PaymentAmount.HasValue
            && (!acceptedBid.HasValue || existingMilestoneAmounts + model.PaymentAmount.Value > acceptedBid.Value))
        {
            ModelState.AddModelError(nameof(model.PaymentAmount), "Milestone amounts cannot exceed the accepted proposal total.");
        }

        if (!ModelState.IsValid)
        {
            var viewModel = await BuildDetailsModelAsync(job, isOwner: true, isHiredFreelancer: false, existingProposal: null);
            viewModel.MilestoneForm = model;
            return View("Details", viewModel);
        }

        var milestone = new ProjectMilestone
        {
            JobRequestId = job.JobRequestId,
            Title = model.Title.Trim(),
            Description = model.Description?.Trim(),
            DueDateUtc = model.DueDateUtc,
            PaymentAmount = model.PaymentAmount,
            Status = MilestoneStatus.Pending
        };
        db.ProjectMilestones.Add(milestone);

        await db.SaveChangesAsync();
        await notifications.AddAsync(
            job.HiredFreelancerId.Value,
            NotificationType.ProjectStatus,
            "New project milestone",
            $"“{model.Title.Trim()}” was added to “{job.Title}”.",
            $"milestone:created:{milestone.ProjectMilestoneId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMilestoneAmount(MilestonePaymentAmountFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }

        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (model.PaymentAmount.HasValue
            && decimal.Round(model.PaymentAmount.Value, 2) != model.PaymentAmount.Value)
        {
            return BadRequest("Use no more than two decimal places.");
        }

        if (milestone.JobRequest.PaymentPlan.HasValue
            || await db.ProjectPayments.AnyAsync(payment => payment.JobRequestId == milestone.JobRequestId))
        {
            return BadRequest("Milestone amounts are locked after the first payment is submitted.");
        }

        if (milestone.Status is MilestoneStatus.Cancelled or MilestoneStatus.Approved)
        {
            return BadRequest("Amounts cannot be changed for cancelled or approved milestones.");
        }

        var acceptedBid = await db.JobProposals
            .Where(proposal => proposal.JobRequestId == milestone.JobRequestId
                && proposal.FreelancerId == milestone.JobRequest.HiredFreelancerId)
            .Select(proposal => (decimal?)proposal.BidAmount)
            .SingleOrDefaultAsync();
        var otherAmounts = await db.ProjectMilestones
            .Where(item => item.JobRequestId == milestone.JobRequestId
                && item.ProjectMilestoneId != milestone.ProjectMilestoneId
                && item.Status != MilestoneStatus.Cancelled)
            .SumAsync(item => item.PaymentAmount ?? 0m);
        if (model.PaymentAmount.HasValue
            && (!acceptedBid.HasValue || otherAmounts + model.PaymentAmount.Value > acceptedBid.Value))
        {
            return BadRequest("Milestone amounts cannot exceed the accepted proposal total.");
        }

        milestone.PaymentAmount = model.PaymentAmount;
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateMilestoneProgress(MilestoneProgressFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        if (!ModelState.IsValid
            || model.Status is not (MilestoneStatus.InProgress or MilestoneStatus.Completed))
        {
            return BadRequest();
        }

        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.ProjectMilestoneId == model.ProjectMilestoneId);
        if (milestone is null)
        {
            return NotFound();
        }

        if (milestone.JobRequest.HiredFreelancerId != userId
            || milestone.JobRequest.Status == JobRequestStatus.Cancelled
            || milestone.Status is MilestoneStatus.Cancelled or MilestoneStatus.Approved)
        {
            return NotFound();
        }

        if (milestone.Status == MilestoneStatus.Completed
            && model.Status == MilestoneStatus.InProgress)
        {
            return BadRequest("Request a revision before moving submitted work back to in progress.");
        }

        milestone.Status = model.Status;
        milestone.ProgressUpdate = model.ProgressUpdate.Trim();
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        var statusText = model.Status == MilestoneStatus.Completed ? "submitted for review" : "updated";
        await notifications.AddAsync(
            milestone.JobRequest.CustomerId,
            NotificationType.ProjectProgress,
            model.Status == MilestoneStatus.Completed ? "Work submitted for review" : "Project progress updated",
            $"“{milestone.Title}” for “{milestone.JobRequest.Title}” was {statusText}: {milestone.ProgressUpdate}",
            $"milestone:progress:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveMilestone(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == id
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }

        if (milestone.Status != MilestoneStatus.Completed
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId)
        {
            return BadRequest();
        }

        var hasVerifiedPayment = milestone.JobRequest.PaymentPlan switch
        {
            ProjectPaymentPlan.FullProject => await db.ProjectPayments.AnyAsync(payment =>
                payment.JobRequestId == milestone.JobRequestId
                && payment.ProjectMilestoneId == null
                && payment.PaymentStatus == PaymentStatus.Successful),
            ProjectPaymentPlan.PerMilestone => await db.ProjectPayments.AnyAsync(payment =>
                payment.ProjectMilestoneId == milestone.ProjectMilestoneId
                && payment.PaymentStatus == PaymentStatus.Successful),
            _ => false
        };
        if (!hasVerifiedPayment)
        {
            TempData["PaymentNotice"] = "Verify payment before approving completed work.";
            return RedirectToAction("Project", "Payments", new { id = milestone.JobRequestId });
        }

        milestone.Status = MilestoneStatus.Approved;
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Project work approved",
            $"Your completed work for “{milestone.Title}” on “{milestone.JobRequest.Title}” was approved.",
            $"milestone:approved:{milestone.ProjectMilestoneId}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestMilestoneRevision(MilestoneRevisionFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }

        if (milestone.Status != MilestoneStatus.Completed
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId)
        {
            return BadRequest();
        }

        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        milestone.Status = MilestoneStatus.RevisionRequested;
        milestone.ProgressUpdate = model.Description.Trim();
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Project revision requested",
            $"A revision was requested for “{milestone.Title}” on “{milestone.JobRequest.Title}”: {milestone.ProgressUpdate}",
            $"milestone:revision:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CancelMilestone(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == id
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }

        if (milestone.Status is MilestoneStatus.Completed
            or MilestoneStatus.Cancelled
            or MilestoneStatus.Approved)
        {
            return BadRequest();
        }

        if (await db.ProjectPayments.AnyAsync(payment =>
                payment.ProjectMilestoneId == milestone.ProjectMilestoneId))
        {
            return BadRequest("A milestone with a payment record cannot be cancelled.");
        }

        milestone.Status = MilestoneStatus.Cancelled;
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        if (milestone.JobRequest.HiredFreelancerId is int freelancerId)
        {
            await notifications.AddAsync(
                freelancerId,
                NotificationType.ProjectStatus,
                "Project milestone cancelled",
                $"“{milestone.Title}” for “{milestone.JobRequest.Title}” was cancelled.",
                $"milestone:cancelled:{milestone.ProjectMilestoneId}",
                projectId: milestone.JobRequestId);
        }
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCancelledMilestone(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == id
                && item.JobRequest.CustomerId == userId
                && item.Status == MilestoneStatus.Cancelled);
        if (milestone is null)
        {
            return NotFound();
        }

        if (await db.ProjectPayments.AnyAsync(payment =>
                payment.ProjectMilestoneId == milestone.ProjectMilestoneId))
        {
            return BadRequest("A milestone with a payment record cannot be deleted.");
        }

        var jobRequestId = milestone.JobRequestId;
        db.ProjectMilestones.Remove(milestone);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = jobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int id, JobRequestStatus status)
    {
        if (status is not (JobRequestStatus.Open or JobRequestStatus.Closed or JobRequestStatus.Cancelled))
        {
            return BadRequest();
        }

        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .SingleOrDefaultAsync(item => item.JobRequestId == id && item.CustomerId == userId);
        if (job is null)
        {
            return NotFound();
        }

        if (job.HiredFreelancerId is not null && status != JobRequestStatus.Cancelled)
        {
            return BadRequest();
        }

        if (job.Status == JobRequestStatus.Cancelled && status != JobRequestStatus.Cancelled)
        {
            return BadRequest();
        }

        if (status == JobRequestStatus.Cancelled
            && await db.ProjectPayments.AnyAsync(payment => payment.JobRequestId == job.JobRequestId))
        {
            return BadRequest("A project with a payment record cannot be cancelled.");
        }

        var wasCancelled = job.Status == JobRequestStatus.Cancelled;
        job.Status = status;
        if (!wasCancelled && status == JobRequestStatus.Cancelled)
        {
            var freelancerIds = job.HiredFreelancerId.HasValue
                ? [job.HiredFreelancerId.Value]
                : await db.JobProposals
                    .Where(proposal => proposal.JobRequestId == job.JobRequestId)
                    .Select(proposal => proposal.FreelancerId)
                    .ToListAsync();
            await notifications.AddToUsersAsync(
                freelancerIds,
                NotificationType.ProjectStatus,
                "Project request cancelled",
                $"The project request “{job.Title}” was cancelled by the customer.",
                $"job-request:cancelled:{job.JobRequestId}",
                projectId: job.JobRequestId);
        }
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteCancelled(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .SingleOrDefaultAsync(item =>
                item.JobRequestId == id
                && item.CustomerId == userId
                && item.Status == JobRequestStatus.Cancelled);
        if (job is null)
        {
            return NotFound();
        }

        db.JobRequests.Remove(job);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
    }

    private async Task<JobRequestDetailsViewModel> BuildDetailsModelAsync(
        JobRequest job,
        bool isOwner,
        bool isHiredFreelancer,
        JobProposal? existingProposal)
    {
        var proposals = isOwner
            ? await db.JobProposals
                .Where(proposal => proposal.JobRequestId == job.JobRequestId)
                .Include(proposal => proposal.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(proposal => proposal.SubmittedAtUtc)
                .ToListAsync()
            : existingProposal is null ? [] : [await db.JobProposals
                .Include(proposal => proposal.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .SingleAsync(proposal => proposal.JobProposalId == existingProposal.JobProposalId)];
        var milestones = isOwner || isHiredFreelancer
            ? await db.ProjectMilestones
                .Where(milestone => milestone.JobRequestId == job.JobRequestId)
                .OrderBy(milestone => milestone.DueDateUtc)
                .ThenBy(milestone => milestone.CreatedAtUtc)
                .ToListAsync()
            : [];

        return new JobRequestDetailsViewModel
        {
            Job = job,
            Proposals = proposals,
            IsOwner = isOwner,
            IsHiredFreelancer = isHiredFreelancer,
            Milestones = milestones,
            AcceptedBidAmount = job.HiredFreelancerId.HasValue
                ? await db.JobProposals
                    .Where(proposal => proposal.JobRequestId == job.JobRequestId
                        && proposal.FreelancerId == job.HiredFreelancerId.Value)
                    .Select(proposal => (decimal?)proposal.BidAmount)
                    .SingleOrDefaultAsync()
                : null,
            PaymentPlan = job.PaymentPlan,
            CanEditMilestoneAmounts = isOwner
                && !job.PaymentPlan.HasValue
                && !await db.ProjectPayments.AnyAsync(payment => payment.JobRequestId == job.JobRequestId),
            ProjectPayments = isOwner || isHiredFreelancer
                ? await db.ProjectPayments
                    .Where(payment => payment.JobRequestId == job.JobRequestId)
                    .OrderByDescending(payment => payment.PaymentDateUtc)
                    .ToListAsync()
                : [],
            CanSubmitProposal = !isOwner
                && User.IsInRole(nameof(UserRole.Freelancer))
                && job.Status == JobRequestStatus.Open
                && existingProposal is null,
            ProposalForm = new JobProposalFormModel
            {
                JobRequestId = job.JobRequestId,
                EstimatedDays = 7
            }
        };
    }

    private bool TryGetUserId(out int userId)
    {
        return int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
