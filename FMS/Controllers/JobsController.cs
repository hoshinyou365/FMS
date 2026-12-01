using System.Security.Claims;
using System.Data;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
public sealed class JobsController(DB db, NotificationService notifications, PrivateFileStorage privateFiles) : Controller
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
                .Include(job => job.Contracts)
                .OrderByDescending(job => job.CreatedAtUtc)
                .ToListAsync()
            : await db.JobRequests
                .Where(job => job.Status == JobRequestStatus.Open || job.HiredFreelancerId == userId)
                .Include(job => job.CustomerProfile)
                    .ThenInclude(profile => profile.User)
                .Include(job => job.Contracts)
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

    [HttpGet]
    public async Task<IActionResult> Workspace(int id)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests
            .Include(item => item.CustomerProfile).ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item => item.JobRequestId == id);
        if (job is null)
            return NotFound();

        if (job.HiredFreelancerId is null)
            return NotFound();
        var isOwner = User.IsInRole(nameof(UserRole.Customer)) && job.CustomerId == userId;
        var isHiredFreelancer = User.IsInRole(nameof(UserRole.Freelancer)) && job.HiredFreelancerId == userId;
        if (!isOwner && !isHiredFreelancer)
            return NotFound();

        return View(await BuildDetailsModelAsync(job, isOwner, isHiredFreelancer, null));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitProject(int jobRequestId)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == jobRequestId && item.HiredFreelancerId == userId);
        if (job is null || job.Status == JobRequestStatus.Cancelled)
            return NotFound();
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, jobRequestId))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");
        if (job.FinalSubmittedAtUtc.HasValue)
            return Conflict("This project has already been submitted for customer approval.");

        var jobDetails = await db.JobDetails.SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId);
        if (jobDetails is not null)
        {
            var latestProgress = await db.ProgressUpdates
                .Where(update => update.JobDetailsId == jobDetails.JobDetailsId
                    && update.Status == ProgressUpdateStatus.Submitted)
                .OrderByDescending(update => update.SubmittedAtUtc)
                .Select(update => (int?)update.ProgressPercentage)
                .FirstOrDefaultAsync();
            if (latestProgress != 100)
                return BadRequest("Submit a progress update at 100% before marking the project ready for client review.");
        }
        else
        {
            var activeMilestones = await db.ProjectMilestones
                .Where(item => item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled)
                .Select(item => item.Status)
                .ToListAsync();
            if (activeMilestones.Count == 0
                || activeMilestones.Any(status => status is not (MilestoneStatus.Completed or MilestoneStatus.Approved)))
                return BadRequest("Complete or submit every active legacy payment milestone before final submission.");
        }

        var submittedAtUtc = DateTime.UtcNow;
        var updated = await db.JobRequests
            .Where(item => item.JobRequestId == jobRequestId
                && item.HiredFreelancerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.FinalSubmittedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.FinalSubmittedAtUtc, submittedAtUtc));
        if (updated == 0)
            return Conflict("This project was already submitted or is no longer available.");

        await notifications.AddAsync(
            job.CustomerId,
            NotificationType.ProjectStatus,
            "Project submitted for approval",
            $"The freelancer submitted “{job.Title}” for your final review.",
            $"project-final-submission:{jobRequestId}:{submittedAtUtc.Ticks}",
            projectId: jobRequestId);
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = jobRequestId,
            AuthorUserId = userId,
            Content = "The freelancer submitted the final project for customer approval.",
            CreatedAtUtc = submittedAtUtc
        });
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Workspace), new { id = jobRequestId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [NonAction]
    public async Task<IActionResult> AddProjectUpdate(ProjectUpdateFormModel model)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId);
        if (job is null)
            return NotFound();
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");
        var isOwner = User.IsInRole(nameof(UserRole.Customer)) && job.CustomerId == userId;
        var isHiredFreelancer = User.IsInRole(nameof(UserRole.Freelancer)) && job.HiredFreelancerId == userId;
        if (job.HiredFreelancerId is null || (!isOwner && !isHiredFreelancer)
            || job.Status == JobRequestStatus.Cancelled)
            return NotFound();
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = job.JobRequestId,
            AuthorUserId = userId,
            Content = model.Content.Trim(),
            ExternalUrl = string.IsNullOrWhiteSpace(model.ExternalUrl) ? null : model.ExternalUrl.Trim(),
            CreatedAtUtc = DateTime.UtcNow
        });
        var partnerId = isOwner ? job.HiredFreelancerId : job.CustomerId;
        if (partnerId.HasValue)
        {
            await notifications.AddAsync(
                partnerId.Value,
                NotificationType.ProjectProgress,
                "Project update",
                $"A new update was posted for “{job.Title}”.",
                $"project-update:{job.JobRequestId}:{userId}:{DateTime.UtcNow.Ticks}",
                projectId: job.JobRequestId);
        }
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Workspace), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(52 * 1024 * 1024)]
    [NonAction]
    public async Task<IActionResult> UploadSubmission(ProjectSubmissionFormModel model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId, token);
        if (job is null)
            return NotFound();
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId, token))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");
        if (job.HiredFreelancerId != userId
            || job.Status == JobRequestStatus.Cancelled
            || job.FinalSubmittedAtUtc.HasValue)
            return NotFound();
        ProjectMilestone? milestone = null;
        if (model.ProjectMilestoneId.HasValue)
        {
            milestone = await db.ProjectMilestones.SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequestId == job.JobRequestId
                && item.Status != MilestoneStatus.Cancelled
                && item.Status != MilestoneStatus.Approved
                && item.Status != MilestoneStatus.Completed, token);
            if (milestone is null)
                return BadRequest("Choose a milestone that is awaiting work or a revision.");
        }
        if (!ModelState.IsValid || model.File is null)
            return BadRequest(ModelState);

        PrivateFile file;
        try
        {
            file = await privateFiles.SaveAsync(model.File, userId, 50L * 1024 * 1024, token);
        }
        catch (InvalidDataException exception)
        {
            return BadRequest(exception.Message);
        }

        db.PrivateFiles.Add(file);
        db.ProjectSubmissions.Add(new ProjectSubmission
        {
            JobRequestId = job.JobRequestId,
            Milestone = milestone,
            FreelancerId = userId,
            PrivateFile = file,
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            UploadedAtUtc = DateTime.UtcNow
        });
        if (milestone is not null)
        {
            milestone.Status = MilestoneStatus.Completed;
            milestone.ProgressUpdate = string.IsNullOrWhiteSpace(model.Description)
                ? $"Submitted deliverable: {file.OriginalFileName}"
                : model.Description.Trim();
            milestone.UpdatedAtUtc = DateTime.UtcNow;
        }
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = job.JobRequestId,
            AuthorUserId = userId,
            Milestone = milestone,
            Content = string.IsNullOrWhiteSpace(model.Description)
                ? "A project file was submitted."
                : model.Description.Trim(),
            Kind = ProjectUpdateKind.MilestoneSubmitted,
            CreatedAtUtc = DateTime.UtcNow
        });
        await notifications.AddAsync(
            job.CustomerId,
            NotificationType.ProjectProgress,
            "Project file submitted",
            $"New work was submitted for “{job.Title}”.",
            $"project-submission:{job.JobRequestId}:{file.StorageName}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        return RedirectToAction(nameof(Workspace), new { id = job.JobRequestId });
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
            EstimatedDays = model.EstimatedDays,
            ResumeFileId = freelancerProfile.ResumeFileId,
            Status = JobApplicationStatus.Pending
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

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProposal(int id, JobProposalFormModel model)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        var proposal = await db.JobProposals.Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.JobProposalId == id && item.FreelancerId == userId);
        if (proposal is null)
            return NotFound();
        if (proposal.Status != JobApplicationStatus.Pending || proposal.JobRequest.Status != JobRequestStatus.Open)
            return BadRequest("Only pending applications for open jobs can be edited.");
        if (!ModelState.IsValid || model.JobRequestId != proposal.JobRequestId)
            return BadRequest(ModelState);

        var submittedAtUtc = DateTime.UtcNow;
        var updated = await db.JobProposals
            .Where(item => item.JobProposalId == id
                && item.Status == JobApplicationStatus.Pending
                && item.JobRequest.Status == JobRequestStatus.Open)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.CoverLetter, model.CoverLetter.Trim())
                .SetProperty(item => item.BidAmount, model.BidAmount)
                .SetProperty(item => item.EstimatedDays, model.EstimatedDays)
                .SetProperty(item => item.SubmittedAtUtc, submittedAtUtc));
        if (updated == 0)
            return Conflict("This application is no longer pending or the job has closed.");
        await notifications.AddAsync(
            proposal.JobRequest.CustomerId,
            NotificationType.ProjectRequest,
            "Application updated",
            $"A freelancer updated their application for “{proposal.JobRequest.Title}”.",
            $"job-application:updated:{proposal.JobProposalId}:{submittedAtUtc.Ticks}",
            projectId: proposal.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = proposal.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> WithdrawProposal(int id)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        var proposal = await db.JobProposals.Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.JobProposalId == id && item.FreelancerId == userId);
        if (proposal is null)
            return NotFound();
        if (proposal.Status != JobApplicationStatus.Pending || proposal.JobRequest.Status != JobRequestStatus.Open)
            return BadRequest("Only pending applications for open jobs can be withdrawn.");

        var updated = await db.JobProposals
            .Where(item => item.JobProposalId == id
                && item.Status == JobApplicationStatus.Pending
                && item.JobRequest.Status == JobRequestStatus.Open)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, JobApplicationStatus.Withdrawn));
        if (updated == 0)
            return Conflict("This application is no longer pending or the job has closed.");
        await notifications.AddAsync(
            proposal.JobRequest.CustomerId,
            NotificationType.ProjectRequest,
            "Application withdrawn",
            $"A freelancer withdrew their application for “{proposal.JobRequest.Title}”.",
            $"job-application:withdrawn:{proposal.JobProposalId}",
            projectId: proposal.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(MyProposals));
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
            .Include(item => item.FreelancerProfile)
                .ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item =>
                item.JobProposalId == proposalId
                && item.JobRequestId == jobRequestId);
        if (proposal is null || proposal.Status != JobApplicationStatus.Pending)
        {
            return NotFound();
        }

        var job = await db.JobRequests
            .Include(item => item.CustomerProfile)
                .ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId && item.CustomerId == userId);
        if (job is null)
            return NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync();
        var hiredAtUtc = DateTime.UtcNow;
        var updated = await db.JobRequests
            .Where(job => job.JobRequestId == jobRequestId
                && job.CustomerId == userId
                && job.Status == JobRequestStatus.Open
                && job.HiredFreelancerId == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(job => job.HiredFreelancerId, proposal.FreelancerId)
                .SetProperty(job => job.HiredAtUtc, hiredAtUtc)
                .SetProperty(job => job.Status, JobRequestStatus.Closed));

        if (updated == 0)
        {
            return Conflict();
        }
        var accepted = await db.JobProposals
            .Where(item => item.JobProposalId == proposal.JobProposalId
                && item.Status == JobApplicationStatus.Pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, JobApplicationStatus.Accepted));
        if (accepted == 0)
            return Conflict();

        if (await db.ProjectContracts.AnyAsync(contract => contract.JobRequestId == jobRequestId))
            return Conflict("A contract already exists for this project.");

        await db.JobProposals
            .Where(item => item.JobRequestId == jobRequestId
                && item.JobProposalId != proposal.JobProposalId
                && item.Status == JobApplicationStatus.Pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, JobApplicationStatus.Rejected));

        var project = await db.JobRequests
            .Where(job => job.JobRequestId == jobRequestId)
            .Select(job => new { job.Title, job.CustomerId })
            .SingleAsync();
        job.HiredAtUtc = hiredAtUtc;
        var milestones = await db.ProjectMilestones
            .Where(item => item.JobRequestId == jobRequestId)
            .ToListAsync();
        var contract = ProjectContractWorkflow.CreateInitial(
            job,
            proposal,
            job.CustomerProfile.User.FullName,
            job.CustomerProfile.User.Email,
            proposal.FreelancerProfile.User.FullName,
            proposal.FreelancerProfile.User.Email,
            milestones,
            userId);
        db.ProjectContracts.Add(contract);
        await db.SaveChangesAsync();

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
        await notifications.AddAsync(
            proposal.FreelancerId,
            NotificationType.ProjectStatus,
            "Your project contract is ready",
            $"Contract version {contract.Version} for “{contract.ProjectTitle}” is ready for your review and acceptance.",
            $"contract:created:{contract.ProjectContractId}:freelancer",
            projectId: jobRequestId);
        await notifications.AddAsync(
            job.CustomerId,
            NotificationType.ProjectStatus,
            "Your project contract is ready",
            $"Contract version {contract.Version} for “{contract.ProjectTitle}” is ready for both parties to review and accept.",
            $"contract:created:{contract.ProjectContractId}:client",
            projectId: jobRequestId);
        var rejectedFreelancerIds = await db.JobProposals
            .Where(item => item.JobRequestId == jobRequestId
                && item.FreelancerId != proposal.FreelancerId
                && item.Status == JobApplicationStatus.Rejected)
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
        await transaction.CommitAsync();
        TempData["ContractNotice"] = $"Hiring confirmed. Contract FMS-{contract.ProjectContractId:000000}, version {contract.Version}, is ready for both parties to review and accept.";
        return RedirectToAction(nameof(Details), new { id = jobRequestId });
    }

    [NonAction]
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before project milestones can be managed.");
        if (job.FinalSubmittedAtUtc.HasValue)
        {
            return BadRequest("No milestones can be added after final project submission.");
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
            return View("Workspace", viewModel);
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
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        db.ProjectMilestones.Add(milestone);

        await db.SaveChangesAsync();
        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            job.JobRequestId,
            userId,
            $"Added project deliverable milestone: {milestone.Title}.");
        await notifications.AddAsync(
            job.HiredFreelancerId.Value,
            NotificationType.ProjectStatus,
            "New project milestone",
            $"“{model.Title.Trim()}” was added to “{job.Title}”.",
            $"milestone:created:{milestone.ProjectMilestoneId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync();
        if (contractRevision is not null)
        {
            await notifications.AddToUsersAsync(
                [contractRevision.ClientId, contractRevision.FreelancerId],
                NotificationType.ProjectStatus,
                "Contract version requires acceptance",
                $"The milestone update created contract version {contractRevision.Version} for “{contractRevision.ProjectTitle}”. Both parties must accept it before work continues.",
                $"contract:milestone-amendment:{contractRevision.ProjectContractId}",
                projectId: contractRevision.JobRequestId);
            await db.SaveChangesAsync();
            TempData["ContractNotice"] = $"Milestone terms were added to contract version {contractRevision.Version}. Both parties must accept it before work continues.";
        }
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Workspace), new { id = job.JobRequestId });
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before project milestones can be managed.");

        if (milestone.JobRequest.FinalSubmittedAtUtc.HasValue)
        {
            return BadRequest("Milestone amounts are locked after final project submission.");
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

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        milestone.PaymentAmount = model.PaymentAmount;
        await db.SaveChangesAsync();
        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            milestone.JobRequestId,
            userId,
            $"Changed the payment amount for milestone “{milestone.Title}” to {model.PaymentAmount?.ToString("C") ?? "not set"}.");
        await db.SaveChangesAsync();
        if (contractRevision is not null)
        {
            await notifications.AddToUsersAsync(
                [contractRevision.ClientId, contractRevision.FreelancerId],
                NotificationType.ProjectStatus,
                "Contract version requires acceptance",
                $"The milestone payment schedule created contract version {contractRevision.Version} for “{contractRevision.ProjectTitle}”. Both parties must accept it before work continues.",
                $"contract:milestone-amendment:{contractRevision.ProjectContractId}",
                projectId: contractRevision.JobRequestId);
            await db.SaveChangesAsync();
            TempData["ContractNotice"] = $"The payment schedule was added to contract version {contractRevision.Version}. Both parties must accept it before work continues.";
        }
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [NonAction]
    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditMilestone(ProjectMilestoneEditFormModel model)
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before project milestones can be managed.");

        if (milestone.JobRequest.FinalSubmittedAtUtc.HasValue)
        {
            return BadRequest("Milestones cannot be edited after final project submission.");
        }

        if (model.DueDateUtc.HasValue
            && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date)
        {
            ModelState.AddModelError(nameof(model.DueDateUtc), "The due date cannot be in the past.");
        }
        if (model.PaymentAmount.HasValue
            && decimal.Round(model.PaymentAmount.Value, 2) != model.PaymentAmount.Value)
        {
            ModelState.AddModelError(nameof(model.PaymentAmount), "Use no more than two decimal places.");
        }
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (milestone.Status != MilestoneStatus.Pending)
        {
            return BadRequest("Only pending milestones can be edited.");
        }

        if (milestone.JobRequest.PaymentPlan.HasValue
            || await db.ProjectPayments.AnyAsync(payment => payment.JobRequestId == milestone.JobRequestId))
        {
            return BadRequest("Milestones cannot be edited after a payment is submitted.");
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
            ModelState.AddModelError(nameof(model.PaymentAmount), "Milestone amounts cannot exceed the accepted proposal total.");
            return BadRequest(ModelState);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        milestone.Title = model.Title.Trim();
        milestone.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
        milestone.DueDateUtc = model.DueDateUtc;
        milestone.PaymentAmount = model.PaymentAmount;
        milestone.UpdatedAtUtc = DateTime.UtcNow;

        if (milestone.JobRequest.HiredFreelancerId is int freelancerId)
        {
            await notifications.AddAsync(
                freelancerId,
                NotificationType.ProjectStatus,
                "Project milestone updated",
                $"“{milestone.Title}” on “{milestone.JobRequest.Title}” was updated by the customer.",
                $"milestone:updated:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
                projectId: milestone.JobRequestId);
        }

        await db.SaveChangesAsync();
        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            milestone.JobRequestId,
            userId,
            $"Updated deliverable milestone “{milestone.Title}” and its agreed details.");
        await db.SaveChangesAsync();
        if (contractRevision is not null)
        {
            await notifications.AddToUsersAsync(
                [contractRevision.ClientId, contractRevision.FreelancerId],
                NotificationType.ProjectStatus,
                "Contract version requires acceptance",
                $"The milestone update created contract version {contractRevision.Version} for “{contractRevision.ProjectTitle}”. Both parties must accept it before work continues.",
                $"contract:milestone-amendment:{contractRevision.ProjectContractId}",
                projectId: contractRevision.JobRequestId);
            await db.SaveChangesAsync();
            TempData["ContractNotice"] = $"The milestone update was added to contract version {contractRevision.Version}. Both parties must accept it before work continues.";
        }
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [NonAction]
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
            || milestone.JobRequest.FinalSubmittedAtUtc.HasValue
            || milestone.Status is MilestoneStatus.Cancelled or MilestoneStatus.Approved)
        {
            return NotFound();
        }
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");

        if (milestone.Status == MilestoneStatus.Completed
            && model.Status == MilestoneStatus.InProgress)
        {
            return BadRequest("Request a revision before moving submitted work back to in progress.");
        }

        milestone.Status = model.Status;
        milestone.ProgressUpdate = model.ProgressUpdate.Trim();
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = milestone.JobRequestId,
            AuthorUserId = userId,
            ProjectMilestoneId = milestone.ProjectMilestoneId,
            Content = milestone.ProgressUpdate,
            Kind = model.Status == MilestoneStatus.Completed
                ? ProjectUpdateKind.MilestoneSubmitted
                : ProjectUpdateKind.General,
            CreatedAtUtc = milestone.UpdatedAtUtc
        });
        var statusText = model.Status == MilestoneStatus.Completed ? "submitted for review" : "updated";
        await notifications.AddAsync(
            milestone.JobRequest.CustomerId,
            NotificationType.ProjectProgress,
            model.Status == MilestoneStatus.Completed ? "Work submitted for review" : "Project progress updated",
            $"“{milestone.Title}” for “{milestone.JobRequest.Title}” was {statusText}: {milestone.ProgressUpdate}",
            $"milestone:progress:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [NonAction]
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");

        if (milestone.Status != MilestoneStatus.Completed
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId)
        {
            return BadRequest();
        }
        if (!milestone.JobRequest.FinalSubmittedAtUtc.HasValue)
        {
            return BadRequest("The freelancer must submit the project for approval first.");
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
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = milestone.JobRequestId,
            AuthorUserId = userId,
            ProjectMilestoneId = milestone.ProjectMilestoneId,
            Content = $"Customer approved “{milestone.Title}”.",
            Kind = ProjectUpdateKind.MilestoneApproved,
            CreatedAtUtc = milestone.UpdatedAtUtc
        });
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Project work approved",
            $"Your completed work for “{milestone.Title}” on “{milestone.JobRequest.Title}” was approved.",
            $"milestone:approved:{milestone.ProjectMilestoneId}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, milestone.JobRequestId);
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [NonAction]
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");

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
        milestone.JobRequest.FinalSubmittedAtUtc = null;
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = milestone.JobRequestId,
            AuthorUserId = userId,
            ProjectMilestoneId = milestone.ProjectMilestoneId,
            Content = milestone.ProgressUpdate,
            Kind = ProjectUpdateKind.RevisionRequested,
            CreatedAtUtc = milestone.UpdatedAtUtc
        });
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Project revision requested",
            $"A revision was requested for “{milestone.Title}” on “{milestone.JobRequest.Title}”: {milestone.ProgressUpdate}",
            $"milestone:revision:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [NonAction]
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
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before project milestones can be managed.");

        if (milestone.Status is not (MilestoneStatus.InProgress or MilestoneStatus.RevisionRequested))
        {
            return BadRequest();
        }
        if (milestone.JobRequest.FinalSubmittedAtUtc.HasValue)
        {
            return BadRequest("A submitted project cannot be cancelled. Request a revision instead.");
        }

        if (await db.ProjectPayments.AnyAsync(payment =>
                payment.ProjectMilestoneId == milestone.ProjectMilestoneId))
        {
            return BadRequest("A milestone with a payment record cannot be cancelled.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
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
        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            milestone.JobRequestId,
            userId,
            $"Cancelled deliverable milestone “{milestone.Title}”.");
        await db.SaveChangesAsync();
        if (contractRevision is not null)
        {
            await notifications.AddToUsersAsync(
                [contractRevision.ClientId, contractRevision.FreelancerId],
                NotificationType.ProjectStatus,
                "Contract version requires acceptance",
                $"The milestone change created contract version {contractRevision.Version} for “{contractRevision.ProjectTitle}”. Both parties must accept it before work continues.",
                $"contract:milestone-amendment:{contractRevision.ProjectContractId}",
                projectId: contractRevision.JobRequestId);
            await db.SaveChangesAsync();
            TempData["ContractNotice"] = $"The milestone change was added to contract version {contractRevision.Version}. Both parties must accept it before work continues.";
        }
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [NonAction]
    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteMilestone(int id)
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
                && (item.Status == MilestoneStatus.Pending || item.Status == MilestoneStatus.Cancelled));
        if (milestone is null)
        {
            return NotFound();
        }
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return Conflict("Both parties must accept the latest project contract before project milestones can be managed.");
        if (milestone.JobRequest.FinalSubmittedAtUtc.HasValue)
        {
            return BadRequest("A milestone cannot be deleted after final project submission.");
        }

        if (milestone.JobRequest.PaymentPlan.HasValue
            || await db.ProjectPayments.AnyAsync(payment => payment.JobRequestId == milestone.JobRequestId))
        {
            return BadRequest("Milestones cannot be deleted after a payment is submitted.");
        }
        if (await db.ProjectUpdates.AnyAsync(update => update.ProjectMilestoneId == id)
            || await db.ProjectSubmissions.AnyAsync(submission => submission.ProjectMilestoneId == id))
        {
            return BadRequest("A milestone with recorded project history cannot be deleted.");
        }

        var jobRequestId = milestone.JobRequestId;
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        db.ProjectMilestones.Remove(milestone);
        await db.SaveChangesAsync();
        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            jobRequestId,
            userId,
            $"Removed deliverable milestone “{milestone.Title}”.");
        await db.SaveChangesAsync();
        if (contractRevision is not null)
        {
            await notifications.AddToUsersAsync(
                [contractRevision.ClientId, contractRevision.FreelancerId],
                NotificationType.ProjectStatus,
                "Contract version requires acceptance",
                $"The milestone change created contract version {contractRevision.Version} for “{contractRevision.ProjectTitle}”. Both parties must accept it before work continues.",
                $"contract:milestone-amendment:{contractRevision.ProjectContractId}",
                projectId: contractRevision.JobRequestId);
            await db.SaveChangesAsync();
            TempData["ContractNotice"] = $"The milestone change was added to contract version {contractRevision.Version}. Both parties must accept it before work continues.";
        }
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Workspace), new { id = jobRequestId });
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
            await ProjectContractWorkflow.MarkCancelledAsync(db, job.JobRequestId);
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

        if (await db.ProjectContracts.AnyAsync(contract => contract.JobRequestId == job.JobRequestId))
            return Conflict("A project with a contract record cannot be deleted.");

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
        var currentContract = await db.ProjectContracts
            .Where(contract => contract.JobRequestId == job.JobRequestId)
            .OrderByDescending(contract => contract.Version)
            .FirstOrDefaultAsync();
        var canProceedUnderContract = await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId);
        var hasFreelancerAcceptedContract = isOwner || isHiredFreelancer
            ? await db.ProjectContracts.AnyAsync(contract => contract.JobRequestId == job.JobRequestId
                && contract.FreelancerAcceptedAtUtc.HasValue)
            : false;
        var currentContractIsActive = currentContract?.ContractStatus == ProjectContractStatus.Active
            && currentContract.FreelancerAcceptedAtUtc.HasValue;
        var proposals = isOwner
            ? await db.JobProposals
                .Where(proposal => proposal.JobRequestId == job.JobRequestId)
                .Include(proposal => proposal.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .Include(proposal => proposal.ResumeFile)
                .OrderByDescending(proposal => proposal.SubmittedAtUtc)
                .ToListAsync()
            : existingProposal is null ? [] : [await db.JobProposals
                .Include(proposal => proposal.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .Include(proposal => proposal.ResumeFile)
                .SingleAsync(proposal => proposal.JobProposalId == existingProposal.JobProposalId)];
        var milestones = isOwner || isHiredFreelancer
            ? await db.ProjectMilestones
                .Where(milestone => milestone.JobRequestId == job.JobRequestId)
                .OrderBy(milestone => milestone.DueDateUtc)
                .ThenBy(milestone => milestone.CreatedAtUtc)
                .ToListAsync()
            : [];
        var jobDetails = isOwner || isHiredFreelancer
            ? await db.JobDetails
                .Where(details => details.JobRequestId == job.JobRequestId)
                .Include(details => details.ReferenceFiles)
                    .ThenInclude(reference => reference.PrivateFile)
                .SingleOrDefaultAsync()
            : null;
        var progressUpdates = jobDetails is not null
            ? await db.ProgressUpdates
                .Where(update => update.JobDetailsId == jobDetails.JobDetailsId
                    && (update.Status == ProgressUpdateStatus.Submitted
                        || isHiredFreelancer && update.FreelancerId == job.HiredFreelancerId))
                .Include(update => update.FreelancerProfile).ThenInclude(profile => profile.User)
                .Include(update => update.ProofFile)
                .OrderByDescending(update => update.CreatedAtUtc)
                .ToListAsync()
            : [];
        var latestProgressPercentage = progressUpdates
            .Where(update => update.Status == ProgressUpdateStatus.Submitted)
            .OrderByDescending(update => update.SubmittedAtUtc)
            .Select(update => (int?)update.ProgressPercentage)
            .FirstOrDefault();
        var canSubmitFinalProject = false;
        if (isHiredFreelancer && canProceedUnderContract && !job.FinalSubmittedAtUtc.HasValue
            && job.Status != JobRequestStatus.Cancelled)
        {
            if (jobDetails is not null)
            {
                canSubmitFinalProject = latestProgressPercentage == 100;
            }
            else
            {
                var activeMilestoneStatuses = await db.ProjectMilestones
                    .Where(milestone => milestone.JobRequestId == job.JobRequestId
                        && milestone.Status != MilestoneStatus.Cancelled)
                    .Select(milestone => milestone.Status)
                    .ToListAsync();
                canSubmitFinalProject = activeMilestoneStatuses.Count > 0
                    && activeMilestoneStatuses.All(status => status is MilestoneStatus.Completed or MilestoneStatus.Approved);
            }
        }
        var projectIsComplete = (isOwner || isHiredFreelancer)
            && await ProjectCompletion.IsCompleteAsync(db, job.JobRequestId);
        var hasCustomerProjectReview = await db.Reviews.AnyAsync(review =>
            review.JobRequestId == job.JobRequestId && review.AuthorUserId == job.CustomerId);
        var hasFreelancerProjectReview = job.HiredFreelancerId.HasValue
            && await db.Reviews.AnyAsync(review =>
                review.JobRequestId == job.JobRequestId && review.AuthorUserId == job.HiredFreelancerId.Value);

        return new JobRequestDetailsViewModel
        {
            Job = job,
            CurrentContract = currentContract,
            CanProceedUnderContract = canProceedUnderContract,
            Proposals = proposals,
            CurrentProposal = existingProposal,
            IsOwner = isOwner,
            IsHiredFreelancer = isHiredFreelancer,
            Milestones = milestones,
            JobDetails = jobDetails,
            CanViewJobDetails = hasFreelancerAcceptedContract,
            JobDetailsForm = jobDetails is null
                ? new JobDetailsFormModel
                {
                    JobRequestId = job.JobRequestId,
                    JobTitle = job.Title,
                    Description = job.Description,
                    DeadlineUtc = job.DeadlineUtc
                }
                : new JobDetailsFormModel
                {
                    JobRequestId = job.JobRequestId,
                    JobTitle = jobDetails.JobTitle,
                    Description = jobDetails.Description,
                    Requirements = jobDetails.Requirements,
                    Deliverables = jobDetails.Deliverables,
                    DeadlineUtc = jobDetails.DeadlineUtc
                },
            ProgressUpdates = progressUpdates,
            LatestProgressPercentage = latestProgressPercentage,
            CanManageJobDetails = isOwner
                && currentContractIsActive
                && !job.FinalSubmittedAtUtc.HasValue
                && !job.ProjectApprovedAtUtc.HasValue
                && job.Status != JobRequestStatus.Cancelled,
            CanCreateProgressUpdate = isHiredFreelancer && jobDetails is not null
                && currentContractIsActive
                && !job.FinalSubmittedAtUtc.HasValue
                && !job.ProjectApprovedAtUtc.HasValue
                && job.Status != JobRequestStatus.Cancelled,
            AcceptedBidAmount = job.HiredFreelancerId.HasValue
                ? await db.JobProposals
                    .Where(proposal => proposal.JobRequestId == job.JobRequestId
                        && proposal.FreelancerId == job.HiredFreelancerId.Value)
                    .Select(proposal => (decimal?)proposal.BidAmount)
                    .SingleOrDefaultAsync()
                : null,
            PaymentPlan = job.PaymentPlan,
            CanEditMilestoneAmounts = false,
            CanEditMilestoneDetails = false,
            ProjectPayments = isOwner || isHiredFreelancer
                ? await db.ProjectPayments
                    .Where(payment => payment.JobRequestId == job.JobRequestId)
                    .OrderByDescending(payment => payment.PaymentDateUtc)
                    .ToListAsync()
                : [],
            ProjectUpdates = isOwner || isHiredFreelancer
                ? await db.ProjectUpdates
                    .Where(update => update.JobRequestId == job.JobRequestId)
                    .Include(update => update.Author)
                    .Include(update => update.Milestone)
                    .OrderByDescending(update => update.CreatedAtUtc)
                    .ToListAsync()
                : [],
            ProjectSubmissions = isOwner || isHiredFreelancer
                ? await db.ProjectSubmissions
                    .Where(submission => submission.JobRequestId == job.JobRequestId)
                    .Include(submission => submission.PrivateFile)
                    .Include(submission => submission.FreelancerProfile).ThenInclude(profile => profile.User)
                    .Include(submission => submission.Milestone)
                    .OrderByDescending(submission => submission.UploadedAtUtc)
                    .ToListAsync()
                : [],
            ProjectReviews = projectIsComplete
                ? await db.Reviews
                    .Where(review => review.JobRequestId == job.JobRequestId)
                    .Include(review => review.Author)
                    .OrderBy(review => review.AuthorUserId)
                    .ToListAsync()
                : [],
            ProjectUpdateForm = new ProjectUpdateFormModel { JobRequestId = job.JobRequestId },
            ProjectSubmissionForm = new ProjectSubmissionFormModel { JobRequestId = job.JobRequestId },
            ProgressUpdateForm = new ProgressUpdateFormModel
            {
                JobDetailsId = jobDetails?.JobDetailsId ?? 0,
                ProgressPercentage = latestProgressPercentage ?? 0
            },
            CanReviewProject = isOwner && projectIsComplete && !hasCustomerProjectReview,
            CanReviewCustomer = isHiredFreelancer && projectIsComplete
                && !hasFreelancerProjectReview,
            CanSubmitFinalProject = canSubmitFinalProject,
            CanApproveProject = isOwner
                && jobDetails is not null
                && job.FinalSubmittedAtUtc.HasValue
                && !job.ProjectApprovedAtUtc.HasValue
                && await ProjectCompletion.HasVerifiedPaymentsForPlanAsync(db, job.JobRequestId, job.PaymentPlan),
            ProjectIsComplete = projectIsComplete,
            HasCustomerProjectReview = hasCustomerProjectReview,
            HasFreelancerProjectReview = hasFreelancerProjectReview,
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
