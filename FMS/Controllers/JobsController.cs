using System.Security.Claims;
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
        var visible = db.JobRequests.Where(j => isCustomer ? j.CustomerId == userId
            : j.Status == JobRequestStatus.Open || j.HiredFreelancerId == userId);
        var jobs = await visible.AsNoTracking().Include(j => j.CustomerProfile).ThenInclude(p => p.User)
            .OrderByDescending(j => j.CreatedAtUtc).ToListAsync();
        return View(new JobBoardViewModel { IsCustomer = isCustomer, Jobs = jobs,
            Tasks = await ProjectTasks.ForAsync(db, visible, isCustomer, userId) });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        return View(new JobRequestFormModel
        {
            Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync()
        });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(JobRequestFormModel model)
    {
        if (model.CategoryId.HasValue && !await db.Categories.AnyAsync(category => category.CategoryId == model.CategoryId))
            ModelState.AddModelError(nameof(model.CategoryId), "Choose an existing category.");
        if (model.ProgressTemplateKey != "custom"
            && !JobProgressTemplateCatalog.Contains(model.ProgressTemplateKey))
            ModelState.AddModelError(nameof(model.ProgressTemplateKey), "Choose a progress template and customize its steps.");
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

        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT UserID FROM Users WITH (UPDLOCK, HOLDLOCK) WHERE UserID = {userId}");
        var existingId = await db.JobRequests.Where(j => j.CustomerId == userId && j.CreationKey == model.CreationKey)
            .Select(j => (int?)j.JobRequestId).SingleOrDefaultAsync();
        if (existingId.HasValue)
            return RedirectToAction(nameof(Details), new { id = existingId });

        var customerProfile = await db.CustomerProfiles.FindAsync(userId);
        if (customerProfile is null)
        {
            customerProfile = new CustomerProfile { CustomerId = userId };
            db.CustomerProfiles.Add(customerProfile);
        }

        var job = new JobRequest
        {
            CreationKey = model.CreationKey,
            CustomerId = userId,
            Title = model.Title.Trim(),
            Description = model.Description.Trim(),
            Budget = model.Budget,
            DeadlineUtc = model.DeadlineUtc,
            Status = JobRequestStatus.Open
        };
        RecommendationCriteria.Apply(model, job);
        for (var index = 0; index < model.ProgressSteps.Count; index++)
        {
            var step = model.ProgressSteps[index];
            job.Milestones.Add(new ProjectMilestone
            {
                Title = step.Title.Trim(),
                Description = string.IsNullOrWhiteSpace(step.Description) ? null : step.Description.Trim(),
                DueDateUtc = step.DueDateUtc,
                SortOrder = index + 1,
                Status = MilestoneStatus.Pending,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }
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
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = "Your job is published. Freelancers can now submit proposals.";
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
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

        return View("Workspace", await BuildDetailsModelAsync(job, isOwner, isHiredFreelancer, null));
    }

    [HttpGet]
    public async Task<IActionResult> Step(int id)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var step = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.ProjectMilestoneId == id);
        if (step is null)
            return NotFound();

        var job = step.JobRequest;
        var isOwner = User.IsInRole(nameof(UserRole.Customer)) && job.CustomerId == userId;
        var isHiredFreelancer = User.IsInRole(nameof(UserRole.Freelancer))
            && job.HiredFreelancerId == userId;
        if (!isOwner && !isHiredFreelancer)
            return NotFound();

        var canProceedUnderContract = await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId);
        return View("Step", new JobStepWorkspaceViewModel
        {
            Job = job,
            Step = step,
            ContractId = await db.ProjectContracts.Where(c => c.JobRequestId == job.JobRequestId)
                .OrderByDescending(c => c.Version).Select(c => (int?)c.ProjectContractId).FirstOrDefaultAsync(),
            PaymentStatus = await StepPaymentStatusAsync(step),
            PaymentAvailable = await PaymentsController.CanRecordPaymentAsync(db, job),
            IsOwner = isOwner,
            IsHiredFreelancer = isHiredFreelancer,
            CanProceedUnderContract = canProceedUnderContract,
            Updates = await db.ProjectUpdates.AsNoTracking()
                .Where(update => update.ProjectMilestoneId == id)
                .Include(update => update.Author)
                .OrderByDescending(update => update.CreatedAtUtc)
                .ToListAsync(),
            Submissions = await db.ProjectSubmissions.AsNoTracking()
                .Where(submission => submission.ProjectMilestoneId == id)
                .Include(submission => submission.PrivateFile)
                .Include(submission => submission.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderByDescending(submission => submission.UploadedAtUtc)
                .ToListAsync()
        });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddJobStep(JobStepEditFormModel model)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        await using var transaction = await ProjectWrite.BeginAsync(db, model.JobRequestId);
        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == model.JobRequestId
            && item.CustomerId == userId
            && item.HiredFreelancerId.HasValue);
        if (job is null)
            return NotFound();
        if (await db.ProjectMilestones.AnyAsync(m => m.JobRequestId == job.JobRequestId && m.CreationKey == model.CreationKey))
            return RedirectToAction(nameof(Workspace), new { id = job.JobRequestId });
        if (!CanManageJobSteps(job))
            return Conflict("Job steps are locked after project submission, completion, or cancellation.");
        if (job.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            return Conflict("New steps cannot be added after a per-step payment schedule has been selected.");
        if (model.DueDateUtc.HasValue && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.DueDateUtc), "Choose today or a future date.");
        if (!ModelState.IsValid)
        {
            ViewData["StepForm"] = model;
            return await Workspace(job.JobRequestId);
        }

        var activeStepCount = await db.ProjectMilestones.CountAsync(item =>
            item.JobRequestId == job.JobRequestId && item.Status != MilestoneStatus.Cancelled);
        if (activeStepCount >= 30)
            return BadRequest("A project can have at most 30 active job steps.");

        var now = DateTime.UtcNow;
        var step = new ProjectMilestone
        {
            CreationKey = model.CreationKey,
            JobRequestId = job.JobRequestId,
            Title = model.Title.Trim(),
            Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim(),
            DueDateUtc = model.DueDateUtc,
            SortOrder = (await db.ProjectMilestones
                .Where(item => item.JobRequestId == job.JobRequestId)
                .Select(item => (int?)item.SortOrder)
                .MaxAsync() ?? 0) + 1,
            Status = MilestoneStatus.Pending,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.ProjectMilestones.Add(step);
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = job.JobRequestId,
            AuthorUserId = userId,
            Milestone = step,
            Content = $"The client added job step “{step.Title}”.",
            CreatedAtUtc = now
        });
        await notifications.AddAsync(
            job.HiredFreelancerId!.Value,
            NotificationType.ProjectProgress,
            "New job step added",
            $"The client added “{step.Title}” to “{job.Title}”.",
            $"job-step:added:{job.JobRequestId}:{now.Ticks}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = "The new job step was added.";
        return RedirectToAction(nameof(Workspace), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateJobStep(JobStepEditFormModel model, long version)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        await using var transaction = await ProjectWrite.BeginAsync(db, model.JobRequestId);
        var step = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequestId == model.JobRequestId
                && item.JobRequest.CustomerId == userId);
        if (step is null)
            return NotFound();
        if (!StepWorkflow.IsCurrent(step, version) || !StepWorkflow.CanUpdate(step.JobRequest, step))
            return StepChanged(step.ProjectMilestoneId);
        if (model.DueDateUtc.HasValue
            && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date
            && model.DueDateUtc.Value.Date != step.DueDateUtc?.Date)
            ModelState.AddModelError(nameof(model.DueDateUtc), "Choose today or a future date.");
        if (!ModelState.IsValid)
        {
            ViewData["StepForm"] = model;
            return await Workspace(step.JobRequestId);
        }

        var now = DateTime.UtcNow;
        step.Title = model.Title.Trim();
        step.Description = string.IsNullOrWhiteSpace(model.Description) ? null : model.Description.Trim();
        step.DueDateUtc = model.DueDateUtc;
        step.UpdatedAtUtc = now;
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = step.JobRequestId,
            AuthorUserId = userId,
            ProjectMilestoneId = step.ProjectMilestoneId,
            Content = $"The client updated job step “{step.Title}”.",
            CreatedAtUtc = now
        });
        await notifications.AddAsync(
            step.JobRequest.HiredFreelancerId!.Value,
            NotificationType.ProjectProgress,
            "Job step updated",
            $"The client updated “{step.Title}” in “{step.JobRequest.Title}”.",
            $"job-step:updated:{step.ProjectMilestoneId}:{now.Ticks}",
            projectId: step.JobRequestId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = "The job step details were updated.";
        return RedirectToAction(nameof(Workspace), new { id = step.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SubmitProject(int jobRequestId, long version)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        await using var transaction = await ProjectWrite.BeginAsync(db, jobRequestId);
        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == jobRequestId && item.HiredFreelancerId == userId);
        if (job is null || job.Status == JobRequestStatus.Cancelled)
            return NotFound();
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, jobRequestId))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");
        if (job.FinalSubmittedAtUtc.HasValue)
            return RedirectToAction(nameof(Workspace), new { id = jobRequestId });

        var jobDetails = await db.JobDetails.SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId);
        var activeSteps = await db.ProjectMilestones
            .Where(item => item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled)
            .Select(item => new { item.Status, item.UpdatedAtUtc })
            .ToListAsync();
        if (version != activeSteps.Select(s => s.UpdatedAtUtc.Ticks).DefaultIfEmpty(0).Max())
        {
            TempData["ProgressNotice"] = "The project steps changed. Check the latest submissions before sending the final project.";
            return RedirectToAction(nameof(Workspace), new { id = jobRequestId });
        }
        if (activeSteps.Count > 0)
        {
            if (activeSteps.Any(step => step.Status is not (MilestoneStatus.Completed or MilestoneStatus.Approved)))
                return BadRequest("Complete every active job step before marking the project ready for client review.");
        }
        else if (jobDetails is not null)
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
            return BadRequest("This project has no progress steps to submit.");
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
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = "Final project submitted. The customer can now review completion.";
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
    public async Task<IActionResult> UploadSubmission(ProjectSubmissionFormModel model, long version, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        await using var transaction = await ProjectWrite.BeginAsync(db, model.JobRequestId, token);
        var job = await db.JobRequests.SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId, token);
        if (job is null)
            return NotFound();
        if (job.HiredFreelancerId != userId)
            return NotFound();
        var milestone = await db.ProjectMilestones.SingleOrDefaultAsync(item =>
            item.ProjectMilestoneId == model.ProjectMilestoneId && item.JobRequestId == job.JobRequestId, token);
        if (milestone is null)
            return NotFound();
        if (!StepWorkflow.IsCurrent(milestone, version) || !StepWorkflow.CanUpdate(job, milestone)
            || !await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId, token))
            return StepChanged(milestone.ProjectMilestoneId);
        ViewData["EvidenceForm"] = true;
        if (!ModelState.IsValid || model.File is null)
            return await Step(milestone.ProjectMilestoneId);

        PrivateFile file;
        try
        {
            file = await privateFiles.SaveAsync(model.File, userId, 50L * 1024 * 1024, token);
        }
        catch (InvalidDataException exception)
        {
            ModelState.AddModelError(nameof(model.File), exception.Message);
            return await Step(milestone.ProjectMilestoneId);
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
        var note = string.IsNullOrWhiteSpace(model.Description)
            ? $"Submitted deliverable: {file.OriginalFileName}" : model.Description.Trim();
        db.ProjectUpdates.Add(StepWorkflow.Record(job, milestone, userId, version, MilestoneStatus.Completed, note));
        await notifications.AddAsync(
            job.CustomerId,
            NotificationType.ProjectProgress,
            "Job-step evidence submitted",
            $"New work evidence was submitted for “{job.Title}”.",
            $"job-step:evidence:{milestone.ProjectMilestoneId}:{file.StorageName}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        TempData["ProgressNotice"] = $"Evidence submitted for {milestone.Title}. The customer will review this step.";
        return RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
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

        await using var transaction = await ProjectWrite.BeginAsync(db, model.JobRequestId);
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
            TempData["ProgressNotice"] = "You already have a proposal for this job.";
            return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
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
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EditProposal(int id, JobProposalFormModel model, long version)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        var projectId = await db.JobProposals.Where(p => p.JobProposalId == id && p.FreelancerId == userId)
            .Select(p => p.JobRequestId).SingleOrDefaultAsync();
        await using var transaction = await ProjectWrite.BeginAsync(db, projectId);
        var proposal = await db.JobProposals.Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.JobProposalId == id && item.FreelancerId == userId);
        if (proposal is null)
            return NotFound();
        if (version != proposal.SubmittedAtUtc.Ticks || proposal.Status != JobApplicationStatus.Pending || proposal.JobRequest.Status != JobRequestStatus.Open)
        {
            TempData["ProgressNotice"] = "This proposal changed. Review its latest details before continuing.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }
        if (model.JobRequestId != projectId)
            return NotFound();
        if (!ModelState.IsValid)
        {
            var result = await Details(projectId);
            if (result is ViewResult page) page.ViewName = "Details";
            return result;
        }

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
        await transaction.CommitAsync();
        return RedirectToAction(nameof(Details), new { id = proposal.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> WithdrawProposal(int id, long version)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        var projectId = await db.JobProposals.Where(p => p.JobProposalId == id && p.FreelancerId == userId)
            .Select(p => p.JobRequestId).SingleOrDefaultAsync();
        await using var transaction = await ProjectWrite.BeginAsync(db, projectId);
        var proposal = await db.JobProposals.Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.JobProposalId == id && item.FreelancerId == userId);
        if (proposal is null)
            return NotFound();
        if (version != proposal.SubmittedAtUtc.Ticks || proposal.Status != JobApplicationStatus.Pending || proposal.JobRequest.Status != JobRequestStatus.Open)
        {
            TempData["ProgressNotice"] = "This proposal changed. Review its latest details before continuing.";
            return RedirectToAction(nameof(Details), new { id = projectId });
        }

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
        await transaction.CommitAsync();
        return RedirectToAction(nameof(MyProposals));
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Hire(int jobRequestId, int proposalId, long version)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        await using var transaction = await ProjectWrite.BeginAsync(db, jobRequestId);
        var proposal = await db.JobProposals
            .Include(item => item.FreelancerProfile)
                .ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item =>
                item.JobProposalId == proposalId
                && item.JobRequestId == jobRequestId);
        if (proposal is null)
        {
            return NotFound();
        }

        var job = await db.JobRequests
            .Include(item => item.CustomerProfile)
                .ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId && item.CustomerId == userId);
        if (job is null)
            return NotFound();

        if (version != proposal.SubmittedAtUtc.Ticks || proposal.Status != JobApplicationStatus.Pending || job.Status != JobRequestStatus.Open)
        {
            TempData["ProgressNotice"] = "The proposal or job changed. Check the current terms before hiring.";
            return RedirectToAction(nameof(Details), new { id = jobRequestId });
        }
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
        return RedirectToAction(nameof(Details), "Contracts", new { id = contract.ProjectContractId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateJobStepPaymentAmount(JobStepPaymentAmountFormModel model, long version)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        await using var transaction = await ProjectWrite.ForStepAsync(db, model.ProjectMilestoneId);
        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId)
            || milestone.JobRequest.Status == JobRequestStatus.Cancelled)
            return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
        if (!StepWorkflow.IsCurrent(milestone, version) || milestone.JobRequest.FinalSubmittedAtUtc.HasValue
            || milestone.JobRequest.PaymentPlan.HasValue || milestone.Status is MilestoneStatus.Cancelled or MilestoneStatus.Approved
            || await db.ProjectPayments.AnyAsync(p => p.JobRequestId == milestone.JobRequestId))
        {
            TempData["PaymentNotice"] = "The step or payment schedule changed. Review the current amounts.";
            return RedirectToAction("Project", "Payments", new { id = milestone.JobRequestId });
        }
        if (model.PaymentAmount.HasValue && decimal.Round(model.PaymentAmount.Value, 2) != model.PaymentAmount.Value)
            ModelState.AddModelError(nameof(model.PaymentAmount), "Use no more than two decimal places.");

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
            ModelState.AddModelError(nameof(model.PaymentAmount), "Step amounts cannot exceed the accepted proposal total.");
        }

        if (!ModelState.IsValid)
        {
            var field = ModelState[nameof(model.PaymentAmount)];
            TempData["AllocationStep"] = milestone.ProjectMilestoneId;
            TempData["AllocationValue"] = field?.AttemptedValue;
            TempData["AllocationError"] = field?.Errors.FirstOrDefault()?.ErrorMessage ?? "Enter a valid step amount.";
            return RedirectToAction("Project", "Payments", new { id = milestone.JobRequestId });
        }
        if (milestone.PaymentAmount == model.PaymentAmount)
            return RedirectToAction("Project", "Payments", new { id = milestone.JobRequestId });
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        milestone.PaymentAmount = model.PaymentAmount;
        await db.SaveChangesAsync();
        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            milestone.JobRequestId,
            userId,
            $"Changed the payment amount for job step “{milestone.Title}” to {model.PaymentAmount?.ToString("C") ?? "not set"}.");
        await db.SaveChangesAsync();
        if (contractRevision is not null)
        {
            await notifications.AddToUsersAsync(
                [contractRevision.ClientId, contractRevision.FreelancerId],
                NotificationType.ProjectStatus,
                "Contract version requires acceptance",
                $"The job-step payment schedule created contract version {contractRevision.Version} for “{contractRevision.ProjectTitle}”. Both parties must accept it before work continues.",
                $"contract:job-step-amendment:{contractRevision.ProjectContractId}",
                projectId: contractRevision.JobRequestId);
            await db.SaveChangesAsync();
            TempData["ContractNotice"] = $"The payment schedule was added to contract version {contractRevision.Version}. Both parties must accept it before work continues.";
        }
        await transaction.CommitAsync();
        return contractRevision is null
            ? RedirectToAction("Project", "Payments", new { id = milestone.JobRequestId })
            : RedirectToAction("Details", "Contracts", new { id = contractRevision.ProjectContractId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateJobStepProgress(JobStepProgressFormModel model, long version)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        await using var transaction = await ProjectWrite.ForStepAsync(db, model.ProjectMilestoneId);
        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.ProjectMilestoneId == model.ProjectMilestoneId);
        if (milestone is null)
        {
            return NotFound();
        }

        if (milestone.JobRequest.HiredFreelancerId != userId)
            return NotFound();
        if (!StepWorkflow.IsCurrent(milestone, version) || !StepWorkflow.CanUpdate(milestone.JobRequest, milestone)
            || !await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return StepChanged(milestone.ProjectMilestoneId);
        if (model.Status is not (MilestoneStatus.InProgress or MilestoneStatus.Completed))
            ModelState.AddModelError(nameof(model.Status), "Choose save progress or submit for review.");
        if (!ModelState.IsValid)
            return await Step(model.ProjectMilestoneId);

        db.ProjectUpdates.Add(StepWorkflow.Record(milestone.JobRequest, milestone, userId, version, model.Status, model.ProgressUpdate.Trim()));
        var statusText = model.Status == MilestoneStatus.Completed ? "submitted for client review" : "updated";
        await notifications.AddAsync(
            milestone.JobRequest.CustomerId,
            NotificationType.ProjectProgress,
            model.Status == MilestoneStatus.Completed ? "Job step submitted for review" : "Job-step progress updated",
            $"Job step “{milestone.Title}” for “{milestone.JobRequest.Title}” was {statusText}: {milestone.ProgressUpdate}",
            $"job-step:progress:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = model.Status == MilestoneStatus.Completed
            ? "The job step was submitted for client review."
            : "Your progress update was saved.";
        return RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveJobStep(int id, long version)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        await using var transaction = await ProjectWrite.ForStepAsync(db, id);
        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == id
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }
        if (!StepWorkflow.IsCurrent(milestone, version) || !StepWorkflow.CanReview(milestone.JobRequest, milestone)
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId
            || !await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return StepChanged(milestone.ProjectMilestoneId);
        if (await StepPaymentStatusAsync(milestone) != PaymentStatus.Successful)
        {
            TempData["ProgressNotice"] = "Payment must be verified by an administrator before you can approve this step.";
            return RedirectToAction(nameof(Step), new { id });
        }

        db.ProjectUpdates.Add(StepWorkflow.Record(milestone.JobRequest, milestone, userId, version, MilestoneStatus.Approved,
            $"The customer approved {milestone.Title}."));
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Job step approved",
            $"Your completed work for job step “{milestone.Title}” on “{milestone.JobRequest.Title}” was approved.",
            $"job-step:approved:{milestone.ProjectMilestoneId}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, milestone.JobRequestId);
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = "The job step was approved.";
        return RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestJobStepRevision(JobStepRevisionFormModel model, long version)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        await using var transaction = await ProjectWrite.ForStepAsync(db, model.ProjectMilestoneId);
        var milestone = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequest.CustomerId == userId);
        if (milestone is null)
        {
            return NotFound();
        }
        if (!StepWorkflow.IsCurrent(milestone, version) || !StepWorkflow.CanReview(milestone.JobRequest, milestone)
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId
            || !await ProjectContractWorkflow.IsProjectReadyAsync(db, milestone.JobRequestId))
            return StepChanged(milestone.ProjectMilestoneId);
        if (!ModelState.IsValid)
            return await Step(model.ProjectMilestoneId);

        var feedback = model.Description.Trim();
        db.ProjectUpdates.Add(StepWorkflow.Record(milestone.JobRequest, milestone, userId, version, MilestoneStatus.RevisionRequested, feedback));
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Job-step revision requested",
            $"A revision was requested for job step “{milestone.Title}” on “{milestone.JobRequest.Title}”: {feedback}",
            $"job-step:revision:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        TempData["ProgressNotice"] = "The revision request was sent.";
        return RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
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

        await using var transaction = await ProjectWrite.BeginAsync(db, id);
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
        await transaction.CommitAsync();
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
        var milestones = isOwner || isHiredFreelancer || job.Status == JobRequestStatus.Open
            ? await db.ProjectMilestones
                .Where(milestone => milestone.JobRequestId == job.JobRequestId)
                .OrderBy(milestone => milestone.SortOrder)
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
        var legacyProgressPercentage = progressUpdates
            .Where(update => update.Status == ProgressUpdateStatus.Submitted)
            .OrderByDescending(update => update.SubmittedAtUtc)
            .Select(update => (int?)update.ProgressPercentage)
            .FirstOrDefault();
        var activeStepCount = milestones.Count(step => step.Status != MilestoneStatus.Cancelled);
        var completedStepCount = milestones.Count(step =>
            step.Status is MilestoneStatus.Completed or MilestoneStatus.Approved);
        var allStepsApproved = activeStepCount == 0
            || milestones.Where(step => step.Status != MilestoneStatus.Cancelled)
                .All(step => step.Status == MilestoneStatus.Approved);
        var latestProgressPercentage = activeStepCount > 0
            ? (int)Math.Round(completedStepCount * 100d / activeStepCount, MidpointRounding.AwayFromZero)
            : legacyProgressPercentage;
        var canSubmitFinalProject = false;
        if (isHiredFreelancer && canProceedUnderContract && !job.FinalSubmittedAtUtc.HasValue
            && job.Status != JobRequestStatus.Cancelled)
        {
            if (activeStepCount > 0)
            {
                canSubmitFinalProject = completedStepCount == activeStepCount;
            }
            else
                canSubmitFinalProject = latestProgressPercentage == 100;
        }
        var projectIsComplete = (isOwner || isHiredFreelancer)
            && await ProjectCompletion.IsCompleteAsync(db, job.JobRequestId);
        var hasCustomerProjectReview = await db.Reviews.AnyAsync(review =>
            review.JobRequestId == job.JobRequestId && review.AuthorUserId == job.CustomerId);
        var hasFreelancerProjectReview = job.HiredFreelancerId.HasValue
            && await db.Reviews.AnyAsync(review =>
                review.JobRequestId == job.JobRequestId && review.AuthorUserId == job.HiredFreelancerId.Value);

        var userId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var tasks = await ProjectTasks.ForAsync(db, db.JobRequests.Where(j => j.JobRequestId == job.JobRequestId), isOwner, userId);
        return new JobRequestDetailsViewModel
        {
            Job = job,
            Next = tasks[job.JobRequestId],
            CurrentContract = isOwner || isHiredFreelancer ? currentContract : null,
            CanProceedUnderContract = canProceedUnderContract,
            Proposals = proposals,
            CurrentProposal = existingProposal,
            IsOwner = isOwner,
            IsHiredFreelancer = isHiredFreelancer,
            Milestones = milestones,
            JobDetails = jobDetails,
            ProgressUpdates = progressUpdates,
            LatestProgressPercentage = latestProgressPercentage,
            AcceptedBidAmount = job.HiredFreelancerId.HasValue
                ? await db.JobProposals
                    .Where(proposal => proposal.JobRequestId == job.JobRequestId
                        && proposal.FreelancerId == job.HiredFreelancerId.Value)
                    .Select(proposal => (decimal?)proposal.BidAmount)
                    .SingleOrDefaultAsync()
                : null,
            PaymentPlan = job.PaymentPlan,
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
            ProjectSubmissionForm = new ProjectSubmissionFormModel { JobRequestId = job.JobRequestId },
            CanReviewProject = isOwner && projectIsComplete && !hasCustomerProjectReview,
            CanReviewCustomer = isHiredFreelancer && projectIsComplete
                && !hasFreelancerProjectReview,
            CanSubmitFinalProject = canSubmitFinalProject,
            CanApproveProject = isOwner
                && job.FinalSubmittedAtUtc.HasValue
                && !job.ProjectApprovedAtUtc.HasValue
                && canProceedUnderContract && job.Status != JobRequestStatus.Cancelled
                && allStepsApproved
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

    private IActionResult StepChanged(int id)
    {
        TempData["ProgressNotice"] = "This step has changed. Check the current submission and available actions below.";
        return RedirectToAction(nameof(Step), new { id });
    }

    private Task<PaymentStatus?> StepPaymentStatusAsync(ProjectMilestone step) =>
        db.ProjectPayments.Where(p => p.JobRequestId == step.JobRequestId
            && (step.JobRequest.PaymentPlan == ProjectPaymentPlan.FullProject && p.ProjectMilestoneId == null
                || step.JobRequest.PaymentPlan == ProjectPaymentPlan.PerMilestone && p.ProjectMilestoneId == step.ProjectMilestoneId))
            .Select(p => (PaymentStatus?)p.PaymentStatus).SingleOrDefaultAsync();

    private static bool CanManageJobSteps(JobRequest job) =>
        job.HiredFreelancerId.HasValue
        && job.Status != JobRequestStatus.Cancelled
        && !job.FinalSubmittedAtUtc.HasValue
        && !job.ProjectApprovedAtUtc.HasValue;

    private bool TryGetUserId(out int userId)
    {
        return int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
