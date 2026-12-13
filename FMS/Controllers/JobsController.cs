using System.Security.Claims;
using System.Data;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
public sealed class JobsController(DB db, NotificationService notifications, PrivateFileStorage privateFiles, ILogger<JobsController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(bool hideCompleted = false, bool showArchived = false)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var isCustomer = User.IsInRole(nameof(UserRole.Customer));
        var query = db.JobRequests.AsNoTracking().AsQueryable();
        query = isCustomer
            ? query.Where(job => job.CustomerId == userId)
            : query.Where(job => (job.Status == JobRequestStatus.Open || job.HiredFreelancerId == userId)
                && (job.ServiceOrderInvitation == null || job.ServiceOrderInvitation.FreelancerId == userId));
        query = showArchived ? query.Where(job => job.IsArchived) : query.Where(job => !job.IsArchived);
        if (hideCompleted) query = query.Where(job => !job.ProjectApprovedAtUtc.HasValue && !job.Contracts.Any(contract => contract.ContractStatus == ProjectContractStatus.Completed));
        query = query.Include(job => job.Proposals)
            .Include(job => job.Contracts)
            .Include(job => job.ProjectPayments);
        if (!isCustomer) query = query.Include(job => job.CustomerProfile).ThenInclude(profile => profile.User);
        query = query.AsSplitQuery();
        var jobs = await query.OrderByDescending(job => job.CreatedAtUtc).ToListAsync();

        return View(new JobBoardViewModel { IsCustomer = isCustomer, HideCompleted = hideCompleted, ShowArchived = showArchived, Jobs = jobs });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public async Task<IActionResult> Create(int? serviceId = null, int? packageId = null)
    {
        var start = DateTime.UtcNow.Date;
        var model = new JobRequestFormModel { StartDateUtc = start, Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync() };
        if (serviceId.HasValue)
        {
            var service = await db.Services.AsNoTracking().Include(item => item.Packages)
                .SingleOrDefaultAsync(item => item.ServiceId == serviceId.Value && item.ServiceStatus == ServiceStatus.Active);
            if (service is not null)
            {
                var package = packageId.HasValue
                    ? service.Packages.SingleOrDefault(item => item.ServicePackageId == packageId.Value)
                    : service.Packages.OrderBy(item => item.Tier).FirstOrDefault();
                model.Title = service.ServiceTitle;
                model.Description = service.Description;
                model.CategoryId = service.CategoryId;
                model.Budget = package?.Price ?? service.Price;
                model.ExpectedDays = package?.DeliveryDays ?? service.DeliveryDays;
                model.DeadlineUtc = start.AddDays(model.ExpectedDays.Value);
                model.SelectedServiceId = service.ServiceId;
                model.SelectedPackageId = package?.ServicePackageId;
                // Remember who owns the service so this order stays with the freelancer
                // the customer deliberately selected.
                model.SelectedFreelancerId = service.FreelancerId;
            }
        }
        return View(model);
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(52 * 1024 * 1024)]
    public async Task<IActionResult> Create(JobRequestFormModel model)
    {
        // A job started from a service must remain assigned to that service's owner.
        // Resolve the owner and package from the database instead of trusting hidden form values.
        Service? selectedService = null;
        ServicePackage? selectedPackage = null;
        int? selectedFreelancerId = null;
        if (model.SelectedServiceId.HasValue)
        {
            selectedService = await db.Services
                .Include(item => item.Packages)
                .SingleOrDefaultAsync(item => item.ServiceId == model.SelectedServiceId.Value
                    && item.ServiceStatus == ServiceStatus.Active);
            if (selectedService is null)
            {
                ModelState.AddModelError(nameof(model.SelectedServiceId), "The selected service is no longer available. Please choose it again.");
            }
            else
            {
                selectedFreelancerId = selectedService.FreelancerId;
                if (model.SelectedPackageId.HasValue)
                {
                    selectedPackage = selectedService.Packages
                        .SingleOrDefault(item => item.ServicePackageId == model.SelectedPackageId.Value);
                    if (selectedPackage is null)
                        ModelState.AddModelError(nameof(model.SelectedPackageId), "The selected package does not belong to this service. Please choose the package again.");
                }

                model.Budget = selectedPackage?.Price ?? selectedService.Price;
                model.MinimumBudget = null;
                model.ExpectedDays = selectedPackage?.DeliveryDays ?? selectedService.DeliveryDays;
            }
        }

        if (model.CategoryId.HasValue && !await db.Categories.AnyAsync(category => category.CategoryId == model.CategoryId))
            ModelState.AddModelError(nameof(model.CategoryId), "Choose an existing category.");
        model.Attachments ??= [];
        var allowedJobAttachmentExtensions = new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".docx", ".zip", ".mp4" };
        foreach (var attachment in model.Attachments.Where(file => file is not null && file.Length > 0))
        {
            try
            {
                await privateFiles.ValidateAsync(attachment, 10L * 1024 * 1024,
                    HttpContext.RequestAborted, allowedJobAttachmentExtensions);
            }
            catch (InvalidDataException exception)
            {
                ModelState.AddModelError(nameof(model.Attachments), $"{Path.GetFileName(attachment.FileName)}: {exception.Message}");
            }
        }
        if (model.ProgressTemplateKey != "custom"
            && !JobProgressTemplateCatalog.Contains(model.ProgressTemplateKey))
            ModelState.AddModelError(nameof(model.ProgressTemplateKey), "Choose a progress template and customize its steps.");
        if (model.StartDateUtc.HasValue && model.StartDateUtc.Value.Date < DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.StartDateUtc), "The start date cannot be in the past.");
        if (model.ExpectedDays.HasValue && model.StartDateUtc.HasValue)
            model.DeadlineUtc = model.StartDateUtc.Value.Date.AddDays(model.ExpectedDays.Value);
        if (model.DeadlineUtc.HasValue && model.DeadlineUtc.Value.Date < DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.DeadlineUtc), "The expected completion date cannot be in the past.");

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
            Status = JobRequestStatus.Open,
            StartDateUtc = model.StartDateUtc?.Date ?? DateTime.UtcNow.Date,
            DeadlineUtc = model.ExpectedDays.HasValue
                ? (model.StartDateUtc?.Date ?? DateTime.UtcNow.Date).AddDays(model.ExpectedDays.Value)
                : model.DeadlineUtc?.Date
        };
        RecommendationCriteria.Apply(model, job);
        if (selectedService is not null && selectedFreelancerId.HasValue)
        {
            job.ServiceOrderInvitation = new ServiceOrderInvitation
            {
                ServiceId = selectedService.ServiceId,
                ServicePackageId = selectedPackage?.ServicePackageId,
                FreelancerId = selectedFreelancerId.Value,
                ServiceTitle = selectedService.ServiceTitle,
                PackageTitle = selectedPackage?.Title ?? "Standard service",
                AgreedPrice = selectedPackage?.Price ?? selectedService.Price,
                DeliveryDays = selectedPackage?.DeliveryDays ?? selectedService.DeliveryDays,
                Status = ServiceOrderInvitationStatus.Pending,
                CreatedAtUtc = DateTime.UtcNow
            };
        }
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
        var savedFiles = new List<PrivateFile>();
        try
        {
            foreach (var upload in model.Attachments.Where(file => file is not null && file.Length > 0))
            {
                var stored = await privateFiles.SaveAsync(upload, userId, 10L * 1024 * 1024, HttpContext.RequestAborted);
                savedFiles.Add(stored);
                db.PrivateFiles.Add(stored);
                db.JobRequestAttachments.Add(new JobRequestAttachment { JobRequestId = job.JobRequestId, PrivateFile = stored });
            }
            if (savedFiles.Count > 0) await db.SaveChangesAsync();
        }
        catch (InvalidDataException exception)
        {
            foreach (var file in savedFiles)
            {
                try { privateFiles.DeleteStoredFile(file); } catch (IOException) { /* best-effort cleanup; no file path is exposed to the user */ }
            }
            TempData["JobAttachmentError"] = exception.Message;
            TempData["ClearJobWizardDraft"] = true;
            return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
        }
        // The job and its attachments have already been saved successfully.
        // Notification fan-out must never make the customer think publishing failed
        // or encourage them to submit the same job again.
        try
        {
            if (selectedFreelancerId.HasValue)
            {
                // The customer already chose this freelancer by ordering their service.
                // Send the proposal invitation directly; do not send them through matching again.
                await notifications.AddAsync(
                    selectedFreelancerId.Value,
                    NotificationType.ProjectRequest,
                    "New service order — your response is needed",
                    $"A client ordered your service “{job.ServiceOrderInvitation!.ServiceTitle}” ({job.ServiceOrderInvitation.PackageTitle}) for “{job.Title}”. Review the request, write your introduction, then accept or decline.",
                    $"service-order:invitation:{job.JobRequestId}:{selectedFreelancerId.Value}",
                    projectId: job.JobRequestId);
            }
            else
            {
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
            }
            await db.SaveChangesAsync();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception,
                "Job request {JobRequestId} was published, but freelancer notifications could not be completed.",
                job.JobRequestId);
            TempData["JobPublishNotice"] = "Your job request was published successfully. Some freelancer notifications may be delayed.";
        }

        TempData["ClearJobWizardDraft"] = true;
        if (selectedFreelancerId.HasValue)
        {
            if (!TempData.ContainsKey("JobPublishNotice"))
                TempData["JobPublishNotice"] = "Your service order was sent directly to the selected freelancer. They must write an introduction and accept or decline your request.";
            return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
        }
        return RedirectToAction("Index", "Recommendations", new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!TryGetUserId(out var userId)) return Forbid();

        var job = await db.JobRequests
            .Include(item => item.Contracts)
            .Include(item => item.Milestones)
            .Include(item => item.Attachments)
                .ThenInclude(item => item.PrivateFile)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.JobRequestId == id && item.CustomerId == userId);
        if (job is null) return NotFound();
        if (job.ProjectApprovedAtUtc.HasValue || job.Status == JobRequestStatus.Cancelled)
            return Conflict("Completed or cancelled job requests cannot be edited.");

        // Once a contract exists, its contents are an immutable legal snapshot.
        // Do not expose job editing here because changing the job must not silently
        // alter an issued contract or its acceptance/payment evidence.
        var latestContract = job.Contracts.OrderByDescending(item => item.Version).FirstOrDefault();
        if (latestContract is not null)
        {
            TempData["JobEditNotice"] = "This job can no longer be edited because a contract has already been issued. Any changes must be agreed through a new contract version.";
            return RedirectToAction(nameof(Details), new { id });
        }

        var model = new JobRequestEditFormModel
        {
            JobRequestId = job.JobRequestId,
            Title = job.Title,
            Description = job.Description,
            MinimumBudget = job.MinimumBudget,
            StartDateUtc = job.StartDateUtc,
            Budget = job.Budget,
            CategoryId = job.CategoryId,
            RequiredSkills = job.RequiredSkills,
            ExpectedDays = job.ExpectedDays,
            PreferredExperienceLevel = job.PreferredExperienceLevel,
            RequiredLanguages = job.RequiredLanguages,
            RequiredTimeZoneId = job.RequiredTimeZoneId,
            RequireAllSkills = job.RequireAllSkills,
            StrictBudget = job.StrictBudget,
            StrictDeadline = job.StrictDeadline,
            DeadlineUtc = job.DeadlineUtc
        };
        ViewBag.Categories = await db.Categories.AsNoTracking()
            .OrderBy(category => category.CategoryName).ToListAsync();
        ViewBag.HasApplications = await db.JobProposals.AnyAsync(proposal => proposal.JobRequestId == id);
        ViewBag.HasPendingContract = latestContract is not null;
        ViewBag.ExistingSteps = job.Milestones
            .Where(step => step.Status != MilestoneStatus.Cancelled)
            .OrderBy(step => step.SortOrder).ToList();
        ViewBag.ExistingAttachments = job.Attachments.ToList();
        return View(model);
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(JobRequestEditFormModel model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();

        var job = await db.JobRequests
            .Include(item => item.Contracts)
            .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId && item.CustomerId == userId);
        if (job is null) return NotFound();
        if (job.ProjectApprovedAtUtc.HasValue || job.Status == JobRequestStatus.Cancelled)
            return Conflict("Completed or cancelled job requests cannot be edited.");

        // Protect immutable contract snapshots. The GET action applies the same rule,
        // but keep this server-side check to prevent a forged POST from changing a job.
        var latestContract = job.Contracts.OrderByDescending(item => item.Version).FirstOrDefault();
        if (latestContract is not null)
        {
            TempData["JobEditNotice"] = "This job can no longer be edited because a contract has already been issued. Any changes must be agreed through a new contract version.";
            return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
        }

        if (model.CategoryId.HasValue
            && !await db.Categories.AnyAsync(category => category.CategoryId == model.CategoryId.Value, token))
            ModelState.AddModelError(nameof(model.CategoryId), "Choose an existing category.");
        if (model.MinimumBudget.HasValue && model.Budget.HasValue && model.MinimumBudget > model.Budget)
            ModelState.AddModelError(nameof(model.MinimumBudget), "Minimum budget cannot exceed maximum budget.");
        if (model.MinimumBudget.HasValue && !model.Budget.HasValue)
            ModelState.AddModelError(nameof(model.Budget), "Enter a maximum budget when a minimum budget is provided.");
        if (model.StartDateUtc.HasValue && model.StartDateUtc.Value.Date < DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.StartDateUtc), "The start date cannot be in the past.");
        if (model.ExpectedDays.HasValue && model.StartDateUtc.HasValue)
            model.DeadlineUtc = model.StartDateUtc.Value.Date.AddDays(model.ExpectedDays.Value);
        if (model.DeadlineUtc.HasValue && model.DeadlineUtc.Value.Date < DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.DeadlineUtc), "The deadline cannot be in the past.");
        if (!string.IsNullOrWhiteSpace(model.RequiredTimeZoneId)
            && !TimeZoneInfo.TryFindSystemTimeZoneById(model.RequiredTimeZoneId, out _))
            ModelState.AddModelError(nameof(model.RequiredTimeZoneId), "Choose a valid time zone.");

        if (!ModelState.IsValid)
        {
            ViewBag.Categories = await db.Categories.AsNoTracking()
                .OrderBy(category => category.CategoryName).ToListAsync(token);
            ViewBag.HasApplications = await db.JobProposals.AnyAsync(proposal => proposal.JobRequestId == model.JobRequestId, token);
            ViewBag.HasPendingContract = latestContract is not null;
            ViewBag.ExistingSteps = await db.ProjectMilestones.AsNoTracking()
                .Where(step => step.JobRequestId == model.JobRequestId && step.Status != MilestoneStatus.Cancelled)
                .OrderBy(step => step.SortOrder).ToListAsync(token);
            ViewBag.ExistingAttachments = await db.JobRequestAttachments.AsNoTracking()
                .Where(attachment => attachment.JobRequestId == model.JobRequestId)
                .Include(attachment => attachment.PrivateFile).ToListAsync(token);
            return View(model);
        }

        var previousTitle = job.Title;
        job.Title = model.Title.Trim();
        job.Description = model.Description.Trim();
        job.MinimumBudget = model.MinimumBudget;
        job.Budget = model.Budget;
        job.CategoryId = model.CategoryId;
        job.RequiredSkills = string.IsNullOrWhiteSpace(model.RequiredSkills) ? null : model.RequiredSkills.Trim();
        job.ExpectedDays = model.ExpectedDays;
        job.PreferredExperienceLevel = model.PreferredExperienceLevel;
        job.RequiredLanguages = string.IsNullOrWhiteSpace(model.RequiredLanguages) ? null : model.RequiredLanguages.Trim();
        job.RequiredTimeZoneId = string.IsNullOrWhiteSpace(model.RequiredTimeZoneId) ? null : model.RequiredTimeZoneId;
        job.RequireAllSkills = model.RequireAllSkills;
        job.StrictBudget = model.StrictBudget;
        job.StrictDeadline = model.StrictDeadline;
        job.StartDateUtc = model.StartDateUtc?.Date;
        job.DeadlineUtc = model.DeadlineUtc?.Date;

        await db.SaveChangesAsync(token);

        var recipientIds = job.HiredFreelancerId.HasValue
            ? new List<int> { job.HiredFreelancerId.Value }
            : await db.JobProposals
                .Where(proposal => proposal.JobRequestId == job.JobRequestId
                    && proposal.Status == JobApplicationStatus.Pending)
                .Select(proposal => proposal.FreelancerId)
                .Distinct()
                .ToListAsync(token);

        if (recipientIds.Count > 0)
        {
            await notifications.AddToUsersAsync(
                recipientIds,
                NotificationType.ProjectRequest,
                "Job request updated",
                $"The client updated the job request “{job.Title}”. Please review the latest details before proceeding.",
                $"job-request:updated:{job.JobRequestId}:{DateTime.UtcNow.Ticks}",
                projectId: job.JobRequestId);
            await db.SaveChangesAsync(token);
        }

        TempData["JobEditNotice"] = previousTitle == job.Title
            ? "Job request updated successfully."
            : "Job request updated successfully. Applicants have been notified of the changes.";
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
    }

    private static string BuildJobRequirements(JobRequest job)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(job.RequiredSkills)) parts.Add($"Required skills: {job.RequiredSkills}");
        if (!string.IsNullOrWhiteSpace(job.RequiredLanguages)) parts.Add($"Required languages: {job.RequiredLanguages}");
        if (!string.IsNullOrWhiteSpace(job.RequiredTimeZoneId)) parts.Add($"Required time zone: {job.RequiredTimeZoneId}");
        if (job.ExpectedDays.HasValue) parts.Add($"Expected duration: {job.ExpectedDays.Value} day(s)");
        return parts.Count == 0 ? "No additional structured requirements were provided." : string.Join(Environment.NewLine, parts);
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
            .Include(item => item.ServiceOrderInvitation)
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

        if (!isOwner && job.ServiceOrderInvitation is not null
            && job.ServiceOrderInvitation.FreelancerId != userId
            && job.HiredFreelancerId != userId)
            return NotFound();

        var existingProposal = User.IsInRole(nameof(UserRole.Freelancer))
            ? await db.JobProposals
                .Include(proposal => proposal.ResumeFile)
                .Include(proposal => proposal.Attachments).ThenInclude(attachment => attachment.PrivateFile)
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

        if (!await ProjectContractWorkflow.IsContractAcceptedAsync(db, job.JobRequestId))
        {
            TempData["WorkspaceNotice"] = "The project workspace unlocks after both the customer and freelancer accept the latest contract version.";
            return RedirectToAction(nameof(Details), new { id });
        }

        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, job.JobRequestId))
        {
            if (isOwner)
            {
                TempData["PaymentNotice"] = "The contract is accepted. Complete payment to unlock the project workspace. For DuitNow QR, upload the payment evidence and wait for administrator verification.";
                return RedirectToAction("Project", "Payments", new { id });
            }

            TempData["WorkspaceNotice"] = "The contract is accepted, but the customer payment must be verified before the project workspace unlocks. DuitNow QR payments require administrator verification.";
            return RedirectToAction(nameof(Details), new { id });
        }

        return View(await BuildDetailsModelAsync(job, isOwner, isHiredFreelancer, null));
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
        if (!canProceedUnderContract)
        {
            if (isOwner && await ProjectContractWorkflow.IsContractAcceptedAsync(db, job.JobRequestId))
            {
                TempData["PaymentNotice"] = "Complete payment before opening project steps. DuitNow QR payments require administrator verification.";
                return RedirectToAction("Project", "Payments", new { id = job.JobRequestId });
            }
            TempData["WorkspaceNotice"] = "This job step unlocks after both parties accept the contract and the customer payment is verified.";
            return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
        }
        return View(new JobStepWorkspaceViewModel
        {
            Job = job,
            Step = step,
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
    public async Task<IActionResult> RemoveJobStep(int jobRequestId, int projectMilestoneId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();

        var step = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == projectMilestoneId
                && item.JobRequestId == jobRequestId
                && item.JobRequest.CustomerId == userId, token);
        if (step is null) return NotFound();

        if (!CanManageJobSteps(step.JobRequest))
            return Conflict("Job steps are locked after project submission, completion, or cancellation.");
        if (step.JobRequest.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            return Conflict("A job step cannot be removed after a per-step payment schedule has been selected.");

        // Only a genuinely untouched step may be removed. Keep it as a cancelled
        // record instead of physically deleting it so history and foreign keys remain safe.
        if (step.Status != MilestoneStatus.Pending)
            return Conflict("Only job steps that have not started can be removed.");

        await using var transaction = await ProjectWrite.ForStepAsync(db, projectMilestoneId);
        await db.Entry(step).ReloadAsync(token);
        if (step.Status != MilestoneStatus.Pending)
            return Conflict("Only job steps that have not started can be removed.");
        var hasStepActivity = await db.ProjectUpdates.AnyAsync(update =>
                update.ProjectMilestoneId == projectMilestoneId, token)
            || await db.ProjectSubmissions.AnyAsync(submission =>
                submission.ProjectMilestoneId == projectMilestoneId, token)
            || await db.ProjectPayments.AnyAsync(payment =>
                payment.ProjectMilestoneId == projectMilestoneId, token);
        if (hasStepActivity)
            return Conflict("This job step has related activity or payment records and cannot be removed.");

        step.Status = MilestoneStatus.Cancelled;
        step.UpdatedAtUtc = DateTime.UtcNow;
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = jobRequestId,
            AuthorUserId = userId,
            Content = $"The client removed the not-started job step “{step.Title}”.",
            CreatedAtUtc = DateTime.UtcNow
        });
        await notifications.AddAsync(
            step.JobRequest.HiredFreelancerId!.Value,
            NotificationType.ProjectProgress,
            "Job step removed",
            $"The client removed the not-started step “{step.Title}” from “{step.JobRequest.Title}”.",
            $"job-step:removed:{projectMilestoneId}",
            projectId: jobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);

        TempData["ProgressNotice"] = "The unstarted job step was removed. Project payments, contract and other steps were not deleted.";
        return RedirectToAction(nameof(Workspace), new { id = jobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddJobStep(JobStepEditFormModel model)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == model.JobRequestId
            && item.CustomerId == userId
            && item.HiredFreelancerId.HasValue);
        if (job is null)
            return NotFound();
        if (!CanManageJobSteps(job))
            return Conflict("Job steps are locked after project submission, completion, or cancellation.");
        if (job.PaymentPlan == ProjectPaymentPlan.PerMilestone)
            return Conflict("New steps cannot be added after a per-step payment schedule has been selected.");
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        if (model.DueDateUtc.HasValue && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date)
            return BadRequest("The step due date cannot be in the past.");

        var activeStepCount = await db.ProjectMilestones.CountAsync(item =>
            item.JobRequestId == job.JobRequestId && item.Status != MilestoneStatus.Cancelled);
        if (activeStepCount >= 30)
            return BadRequest("A project can have at most 30 active job steps.");

        var now = DateTime.UtcNow;
        var step = new ProjectMilestone
        {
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
        TempData["ProgressNotice"] = "The new job step was added.";
        return RedirectToAction(nameof(Workspace), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateJobStep(JobStepEditFormModel model)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var step = await db.ProjectMilestones
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item =>
                item.ProjectMilestoneId == model.ProjectMilestoneId
                && item.JobRequestId == model.JobRequestId
                && item.JobRequest.CustomerId == userId);
        if (step is null)
            return NotFound();
        if (!CanEditJobStep(step.JobRequest, step))
            return Conflict("Only active, incomplete job steps can be edited.");
        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        if (model.DueDateUtc.HasValue
            && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date
            && model.DueDateUtc.Value.Date != step.DueDateUtc?.Date)
            return BadRequest("The step due date cannot be changed to a date in the past.");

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
        TempData["ProgressNotice"] = "The job step details were updated.";
        return RedirectToAction(nameof(Workspace), new { id = step.JobRequestId });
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
            return Conflict("This project has already been submitted for client approval.");

        if (await db.ProjectMilestones.AnyAsync(item =>
                item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled))
            return Conflict("This project uses step-by-step client approval. The freelancer does not need to submit a separate final review; the client can approve submitted steps and mark the project as done in the workspace.");

        var jobDetails = await db.JobDetails.SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId);
        var activeSteps = await db.ProjectMilestones
            .Where(item => item.JobRequestId == jobRequestId && item.Status != MilestoneStatus.Cancelled)
            .Select(item => item.Status)
            .ToListAsync();
        if (jobDetails is not null)
        {
            // For the current Job Details workflow, one final 100% submission replaces
            // individual step approvals. Progress evidence remains available in the workspace.
            var latestProgress = await db.ProgressUpdates
                .Where(update => update.JobDetailsId == jobDetails.JobDetailsId
                    && update.Status == ProgressUpdateStatus.Submitted)
                .OrderByDescending(update => update.SubmittedAtUtc)
                .Select(update => (int?)update.ProgressPercentage)
                .FirstOrDefaultAsync();
            if (latestProgress != 100)
                return BadRequest("Submit a progress update at 100% before marking the project ready for client review.");
        }
        else if (activeSteps.Count > 0)
        {
            // Keep compatibility with older milestone-only projects.
            if (activeSteps.Any(status => status is not (MilestoneStatus.Completed or MilestoneStatus.Approved)))
                return BadRequest("Complete every active job step before marking the project ready for client review.");
        }
        else
        {
            return BadRequest("This project has no progress updates or job steps to submit.");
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
            Content = "The freelancer submitted the final project for client approval.",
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
                return BadRequest("Choose a job step that is awaiting work or a revision.");
        }
        if (!ModelState.IsValid || model.File is null)
            return BadRequest(ModelState);
        if (milestone is not null && string.IsNullOrWhiteSpace(model.ProgressUpdate))
            return BadRequest("Enter a progress description and upload evidence before submitting this step.");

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
            milestone.ProgressUpdate = model.ProgressUpdate!.Trim();
            milestone.UpdatedAtUtc = DateTime.UtcNow;
        }
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = job.JobRequestId,
            AuthorUserId = userId,
            Milestone = milestone,
            Content = milestone is null
                ? (string.IsNullOrWhiteSpace(model.Description) ? "A project file was submitted." : model.Description.Trim())
                : model.ProgressUpdate!.Trim(),
            Kind = ProjectUpdateKind.MilestoneSubmitted,
            CreatedAtUtc = DateTime.UtcNow
        });
        await notifications.AddAsync(
            job.CustomerId,
            NotificationType.ProjectProgress,
            "Job-step evidence submitted",
            $"New work evidence was submitted for “{job.Title}”.",
            $"project-submission:{job.JobRequestId}:{file.StorageName}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        TempData["ProgressNotice"] = milestone is null
            ? "The project file was uploaded."
            : "Your progress description and required evidence were submitted. The job step is now waiting for client review.";
        return milestone is null
            ? RedirectToAction(nameof(Workspace), new { id = job.JobRequestId })
            : RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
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
            .Include(proposal => proposal.Attachments).ThenInclude(attachment => attachment.PrivateFile)
            .Include(proposal => proposal.JobRequest)
                .ThenInclude(job => job.Contracts)
            .Include(proposal => proposal.JobRequest)
                .ThenInclude(job => job.ProjectPayments)
            .OrderByDescending(proposal => proposal.SubmittedAtUtc)
            .ToListAsync();

        return View(proposals);
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(52 * 1024 * 1024)]
    public async Task<IActionResult> SubmitProposal(JobProposalFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var job = await db.JobRequests
            .Include(item => item.CustomerProfile)
                .ThenInclude(profile => profile.User)
            .Include(item => item.ServiceOrderInvitation)
            .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId);
        if (job is null)
        {
            return NotFound();
        }

        if (job.Status != JobRequestStatus.Open || job.CustomerId == userId || job.ServiceOrderInvitation is not null)
        {
            return BadRequest("This request was sent directly to a selected freelancer and does not accept public proposals.");
        }

        if (await db.JobProposals.AnyAsync(proposal =>
                proposal.JobRequestId == model.JobRequestId && proposal.FreelancerId == userId))
        {
            return Conflict();
        }

        model.CoverLetter = model.CoverLetter?.Trim() ?? string.Empty;
        model.SupportingFiles ??= [];
        await ValidateProposalSupportingFilesAsync(model.SupportingFiles, nameof(model.SupportingFiles), HttpContext.RequestAborted);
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

        var proposal = new JobProposal
        {
            JobRequestId = job.JobRequestId,
            FreelancerId = userId,
            CoverLetter = model.CoverLetter.Trim(),
            BidAmount = model.BidAmount,
            EstimatedDays = model.EstimatedDays,
            ResumeFileId = freelancerProfile.ResumeFileId,
            Status = JobApplicationStatus.Pending
        };
        db.JobProposals.Add(proposal);
        var savedProposalFiles = new List<PrivateFile>();
        await using var proposalTransaction = await db.Database.BeginTransactionAsync(HttpContext.RequestAborted);
        try
        {
            await SaveProposalSupportingFilesAsync(proposal, userId, model.SupportingFiles, savedProposalFiles, HttpContext.RequestAborted);
            await db.SaveChangesAsync(HttpContext.RequestAborted);
            await proposalTransaction.CommitAsync(HttpContext.RequestAborted);
        }
        catch
        {
            foreach (var file in savedProposalFiles)
            {
                try { privateFiles.DeleteStoredFile(file); } catch (IOException) { /* best-effort cleanup */ }
            }
            throw;
        }

        // Keep the submitted application even if the notification insert fails. The
        // customer can still compare the proposal from the job details page.
        try
        {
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
            await db.SaveChangesAsync(HttpContext.RequestAborted);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception,
                "Proposal {JobRequestId}/{FreelancerId} was saved, but the customer notification could not be completed.",
                job.JobRequestId, userId);
            TempData["JobPublishNotice"] = "Your application was submitted successfully. The customer notification may be delayed.";
        }
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(52 * 1024 * 1024)]
    public async Task<IActionResult> AcceptServiceInvitation(ServiceInvitationAcceptFormModel model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        model.Introduction = model.Introduction?.Trim() ?? string.Empty;
        model.SupportingFiles ??= [];
        if (model.Introduction.Length < 10)
            ModelState.AddModelError(nameof(model.Introduction), "Write an introduction containing at least 10 characters before accepting the service order.");
        await ValidateProposalSupportingFilesAsync(model.SupportingFiles, nameof(model.SupportingFiles), token);
        if (!ModelState.IsValid)
        {
            var invalidInvitation = await db.ServiceOrderInvitations
                .Include(item => item.JobRequest).ThenInclude(job => job.CustomerProfile).ThenInclude(profile => profile.User)
                .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId && item.FreelancerId == userId, token);
            if (invalidInvitation is null) return NotFound();
            var invalidView = await BuildDetailsModelAsync(invalidInvitation.JobRequest, false, false, null);
            invalidView.ServiceInvitationAcceptForm = model;
            return View("Details", invalidView);
        }
        var savedFiles = new List<PrivateFile>();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            var invitation = await db.ServiceOrderInvitations
                .Include(item => item.JobRequest).ThenInclude(job => job.CustomerProfile).ThenInclude(profile => profile.User)
                .Include(item => item.JobRequest).ThenInclude(job => job.Milestones)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .SingleOrDefaultAsync(item => item.JobRequestId == model.JobRequestId && item.FreelancerId == userId, token);
            if (invitation is null) return NotFound();
            var job = invitation.JobRequest;
            if (invitation.Status != ServiceOrderInvitationStatus.Pending
                || job.Status != JobRequestStatus.Open || job.HiredFreelancerId.HasValue
                || await db.ProjectContracts.AnyAsync(contract => contract.JobRequestId == job.JobRequestId, token))
                return Conflict("This service order is no longer awaiting your response.");

            var proposal = new JobProposal
            {
                JobRequestId = job.JobRequestId,
                FreelancerId = userId,
                CoverLetter = model.Introduction.Trim(),
                BidAmount = invitation.AgreedPrice,
                EstimatedDays = invitation.DeliveryDays,
                ResumeFileId = invitation.FreelancerProfile.ResumeFileId,
                Status = JobApplicationStatus.Accepted
            };
            db.JobProposals.Add(proposal);
            await SaveProposalSupportingFilesAsync(proposal, userId, model.SupportingFiles, savedFiles, token);

            var now = DateTime.UtcNow;
            invitation.Status = ServiceOrderInvitationStatus.Accepted;
            invitation.RespondedAtUtc = now;
            job.HiredFreelancerId = userId;
            job.HiredAtUtc = now;
            job.Status = JobRequestStatus.Closed;
            await db.SaveChangesAsync(token);

            var contract = ProjectContractWorkflow.CreateInitial(
                job, proposal,
                job.CustomerProfile.User.FullName, job.CustomerProfile.User.Email,
                invitation.FreelancerProfile.User.FullName, invitation.FreelancerProfile.User.Email,
                job.Milestones, userId);
            db.ProjectContracts.Add(contract);
            await db.SaveChangesAsync(token);

            await notifications.AddAsync(
                job.CustomerId, NotificationType.ProjectStatus,
                "Freelancer accepted — project contract ready",
                $"{invitation.FreelancerProfile.User.FullName} accepted “{job.Title}”. Contract version {contract.Version} is ready for both parties to review and accept.",
                $"contract:created:{contract.ProjectContractId}:client", projectId: job.JobRequestId);
            await notifications.AddAsync(
                userId, NotificationType.ProjectStatus,
                "You are hired — project contract ready",
                $"You accepted “{job.Title}”. Contract version {contract.Version} is ready for your review and acceptance.",
                $"contract:created:{contract.ProjectContractId}:freelancer", projectId: job.JobRequestId);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return RedirectToAction("Details", "Contracts", new { id = contract.ProjectContractId });
        }
        catch
        {
            foreach (var file in savedFiles)
            {
                try { privateFiles.DeleteStoredFile(file); } catch (IOException) { /* best-effort cleanup */ }
            }
            throw;
        }
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeclineServiceInvitation(int jobRequestId, string? reason, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        if (!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length > 2000)
            ModelState.AddModelError(nameof(reason), "The optional reason cannot exceed 2,000 characters.");
        if (!ModelState.IsValid) return BadRequest(ModelState);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var invitation = await db.ServiceOrderInvitations
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.JobRequestId == jobRequestId && item.FreelancerId == userId, token);
        if (invitation is null) return NotFound();
        if (invitation.Status != ServiceOrderInvitationStatus.Pending
            || invitation.JobRequest.Status != JobRequestStatus.Open
            || invitation.JobRequest.HiredFreelancerId.HasValue)
            return Conflict("This service order is no longer awaiting your response.");

        invitation.Status = ServiceOrderInvitationStatus.Declined;
        invitation.DeclineReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        invitation.RespondedAtUtc = DateTime.UtcNow;
        var notificationText = string.IsNullOrWhiteSpace(invitation.DeclineReason)
            ? $"The freelancer declined your service order for “{invitation.JobRequest.Title}”. No reason was provided."
            : $"The freelancer declined your service order for “{invitation.JobRequest.Title}”. Reason: {invitation.DeclineReason}";
        await notifications.AddAsync(
            invitation.JobRequest.CustomerId, NotificationType.ProjectRequest,
            "Freelancer declined your service order", notificationText,
            $"service-order:declined:{jobRequestId}", projectId: jobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        TempData["JobPublishNotice"] = "You declined this service order. The client has been notified.";
        return RedirectToAction(nameof(Details), new { id = jobRequestId });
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

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateJobStepPaymentAmount(JobStepPaymentAmountFormModel model)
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
        var paymentAmountText = model.PaymentAmount.HasValue
    ? "RM " + model.PaymentAmount.Value.ToString(
        "N2",
        System.Globalization.CultureInfo.GetCultureInfo("en-MY"))
    : "not set";

        var contractRevision = await ProjectContractWorkflow.CreateAmendmentAsync(
            db,
            milestone.JobRequestId,
            userId,
            $"Changed the payment amount for job step “{milestone.Title}” to {paymentAmountText}.");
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
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateJobStepProgress(JobStepProgressFormModel model)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        // This legacy endpoint may save an in-progress note, but it must never mark a
        // step as completed. Completion now goes through UploadSubmission, which requires
        // a real evidence file and a progress description in the same request.
        if (!ModelState.IsValid || model.Status != MilestoneStatus.InProgress)
        {
            return BadRequest("To submit a step for client review, upload the required evidence with your progress description.");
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

        if (milestone.Status == MilestoneStatus.Completed)
            return Conflict("A completed job step can only be updated after the client requests a revision.");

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
        var statusText = model.Status == MilestoneStatus.Completed ? "submitted for client review" : "updated";
        await notifications.AddAsync(
            milestone.JobRequest.CustomerId,
            NotificationType.ProjectProgress,
            model.Status == MilestoneStatus.Completed ? "Job step submitted for review" : "Job-step progress updated",
            $"Job step “{milestone.Title}” for “{milestone.JobRequest.Title}” was {statusText}: {milestone.ProgressUpdate}",
            $"job-step:progress:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        TempData["ProgressNotice"] = model.Status == MilestoneStatus.Completed
            ? "The job step was submitted for client review."
            : "Your progress update was saved.";
        return RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveJobStep(int id)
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
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId
            || milestone.JobRequest.ProjectApprovedAtUtc.HasValue)
        {
            return BadRequest();
        }
        var hasStepEvidence = await db.ProjectSubmissions.AnyAsync(submission =>
            submission.JobRequestId == milestone.JobRequestId
            && submission.ProjectMilestoneId == milestone.ProjectMilestoneId);
        if (!hasStepEvidence)
            return BadRequest("This step cannot be approved until the freelancer uploads its required evidence.");

        // Approving an individual job step records client acceptance of that step.
        // The overall payout is released only after the client marks the whole project done.
        milestone.Status = MilestoneStatus.Approved;
        milestone.UpdatedAtUtc = DateTime.UtcNow;
        db.ProjectUpdates.Add(new ProjectUpdate
        {
            JobRequestId = milestone.JobRequestId,
            AuthorUserId = userId,
            ProjectMilestoneId = milestone.ProjectMilestoneId,
            Content = $"The client approved job step “{milestone.Title}”.",
            Kind = ProjectUpdateKind.MilestoneApproved,
            CreatedAtUtc = milestone.UpdatedAtUtc
        });
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Job step approved",
            $"Your completed work for job step “{milestone.Title}” on “{milestone.JobRequest.Title}” was approved.",
            $"job-step:approved:{milestone.ProjectMilestoneId}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, milestone.JobRequestId);
        var hasUnapprovedSteps = await db.ProjectMilestones.AnyAsync(step =>
            step.JobRequestId == milestone.JobRequestId
            && step.Status != MilestoneStatus.Cancelled
            && step.Status != MilestoneStatus.Approved);
        TempData["ProgressNotice"] = hasUnapprovedSteps
            ? "The job step was approved. Other unfinished or submitted steps still need attention."
            : "All active job steps are approved. The project Done button is now available in the workspace.";
        return RedirectToAction(nameof(Workspace), new { id = milestone.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveAllCompletedJobSteps(int jobRequestId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await db.JobRequests.SingleOrDefaultAsync(item =>
            item.JobRequestId == jobRequestId
            && item.CustomerId == userId
            && item.HiredFreelancerId.HasValue, token);
        if (job is null)
            return NotFound();
        if (job.Status == JobRequestStatus.Cancelled || job.ProjectApprovedAtUtc.HasValue)
            return Conflict("This project is no longer available for step approval.");
        if (!await ProjectContractWorkflow.IsProjectReadyAsync(db, jobRequestId, token))
            return Conflict("Both parties must accept the latest project contract before work can proceed.");

        await using var approvalTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);

        // Only steps the freelancer has actually submitted are eligible. Pending,
        // InProgress and RevisionRequested steps are deliberately left untouched.
        var submittedSteps = await db.ProjectMilestones
            .Where(step => step.JobRequestId == jobRequestId
                && step.Status == MilestoneStatus.Completed
                && db.ProjectSubmissions.Any(submission =>
                    submission.JobRequestId == jobRequestId
                    && submission.ProjectMilestoneId == step.ProjectMilestoneId))
            .OrderBy(step => step.SortOrder)
            .ThenBy(step => step.ProjectMilestoneId)
            .ToListAsync(token);

        if (submittedSteps.Count == 0)
        {
            TempData["ProgressNotice"] = "There are no submitted steps with required evidence waiting for approval. Unfinished or evidence-missing steps were left unchanged.";
            return RedirectToAction(nameof(Workspace), new { id = jobRequestId });
        }

        var approvedAtUtc = DateTime.UtcNow;
        foreach (var step in submittedSteps)
        {
            step.Status = MilestoneStatus.Approved;
            step.UpdatedAtUtc = approvedAtUtc;
            db.ProjectUpdates.Add(new ProjectUpdate
            {
                JobRequestId = jobRequestId,
                AuthorUserId = userId,
                ProjectMilestoneId = step.ProjectMilestoneId,
                Content = $"The client approved submitted job step “{step.Title}” using Approve All.",
                Kind = ProjectUpdateKind.MilestoneApproved,
                CreatedAtUtc = approvedAtUtc
            });
        }

        var freelancerId = job.HiredFreelancerId!.Value;
        await notifications.AddAsync(
            freelancerId,
            NotificationType.ProjectStatus,
            "Submitted job steps approved",
            $"The client approved {submittedSteps.Count} submitted step(s) for “{job.Title}”. Any unfinished or revision-requested steps remain open.",
            $"job-steps:approve-all:{jobRequestId}:{approvedAtUtc.Ticks}",
            projectId: jobRequestId);
        await db.SaveChangesAsync(token);
        await approvalTransaction.CommitAsync(token);

        var hasUnapprovedSteps = await db.ProjectMilestones.AnyAsync(step =>
            step.JobRequestId == jobRequestId
            && step.Status != MilestoneStatus.Cancelled
            && step.Status != MilestoneStatus.Approved, token);
        TempData["ProgressNotice"] = hasUnapprovedSteps
            ? $"Approved {submittedSteps.Count} submitted step(s). Unfinished steps were left unchanged. Approve All will remain available when more steps are submitted."
            : $"Approved all {submittedSteps.Count} submitted step(s). All active steps are now approved; the project Done button is available below.";

        return RedirectToAction(nameof(Workspace), new { id = jobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestJobStepRevision(JobStepRevisionFormModel model)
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
            || milestone.JobRequest.HiredFreelancerId is not int freelancerId
            || milestone.JobRequest.ProjectApprovedAtUtc.HasValue)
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
            "Job-step revision requested",
            $"A revision was requested for job step “{milestone.Title}” on “{milestone.JobRequest.Title}”: {milestone.ProgressUpdate}",
            $"job-step:revision:{milestone.ProjectMilestoneId}:{milestone.UpdatedAtUtc.Ticks}",
            projectId: milestone.JobRequestId);
        await db.SaveChangesAsync();
        TempData["ProgressNotice"] = "The revision request was sent.";
        return RedirectToAction(nameof(Step), new { id = milestone.ProjectMilestoneId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Archive(int id, bool archive = true)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        var job = await db.JobRequests.SingleOrDefaultAsync(item => item.JobRequestId == id && item.CustomerId == userId);
        if (job is null) return NotFound();
        var completed = job.ProjectApprovedAtUtc.HasValue || await db.ProjectContracts.AnyAsync(contract => contract.JobRequestId == id && contract.ContractStatus == ProjectContractStatus.Completed);
        if (archive && !completed) return BadRequest("Only completed jobs can be archived.");
        job.IsArchived = archive;
        await db.SaveChangesAsync();
        TempData["JobBoardNotice"] = archive ? "Completed job archived." : "Job restored to your main list.";
        return RedirectToAction(nameof(Index), new { showArchived = archive });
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
            .Include(item => item.ServiceOrderInvitation)
            .SingleOrDefaultAsync(item => item.JobRequestId == id && item.CustomerId == userId);
        if (job is null)
        {
            return NotFound();
        }

        if (job.HiredFreelancerId is not null && status != JobRequestStatus.Cancelled)
        {
            return BadRequest();
        }

        if (job.ServiceOrderInvitation?.Status == ServiceOrderInvitationStatus.Pending
            && status == JobRequestStatus.Closed)
        {
            return BadRequest("This service order is waiting for the selected freelancer. Cancel it if you no longer want to proceed.");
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
            List<int> freelancerIds;
            if (job.HiredFreelancerId.HasValue)
            {
                freelancerIds = [job.HiredFreelancerId.Value];
            }
            else if (job.ServiceOrderInvitation is not null)
            {
                freelancerIds = [job.ServiceOrderInvitation.FreelancerId];
            }
            else
            {
                freelancerIds = await db.JobProposals
                    .Where(proposal => proposal.JobRequestId == job.JobRequestId)
                    .Select(proposal => proposal.FreelancerId)
                    .ToListAsync();
            }
            await notifications.AddToUsersAsync(
                freelancerIds,
                NotificationType.ProjectStatus,
                "Project request cancelled",
                $"The project request “{job.Title}” was cancelled by the client.",
                $"job-request:cancelled:{job.JobRequestId}",
                projectId: job.JobRequestId);
            await ProjectContractWorkflow.MarkCancelledAsync(db, job.JobRequestId);
        }
        await db.SaveChangesAsync();
        TempData["JobStatusNotice"] = status switch
        {
            JobRequestStatus.Open => "Your job request has been reopened and is visible to freelancers again.",
            JobRequestStatus.Closed => "Your job request has been closed.",
            JobRequestStatus.Cancelled => "Your project request has been cancelled.",
            _ => "Your job request status has been updated."
        };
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
                .Include(proposal => proposal.Attachments).ThenInclude(attachment => attachment.PrivateFile)
                .OrderByDescending(proposal => proposal.SubmittedAtUtc)
                .ToListAsync()
            : existingProposal is null ? [] : [await db.JobProposals
                .Include(proposal => proposal.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .Include(proposal => proposal.ResumeFile)
                .Include(proposal => proposal.Attachments).ThenInclude(attachment => attachment.PrivateFile)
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
        var approvedStepCount = milestones.Count(step =>
            step.Status == MilestoneStatus.Approved);
        var allActiveStepsApproved = activeStepCount > 0 && approvedStepCount == activeStepCount;
        var allApprovedStepsHaveEvidence = activeStepCount == 0 || !await db.ProjectMilestones.AsNoTracking()
            .Where(step => step.JobRequestId == job.JobRequestId
                && step.Status == MilestoneStatus.Approved)
            .AnyAsync(step => !db.ProjectSubmissions.Any(submission =>
                submission.JobRequestId == job.JobRequestId
                && submission.ProjectMilestoneId == step.ProjectMilestoneId));

        // When a project has job steps, their submitted/approved states are the
        // source of truth. Only older projects without steps use the legacy 0–100
        // progress update and final-submission workflow.
        var latestProgressPercentage = activeStepCount > 0
            ? (int)Math.Round(completedStepCount * 100d / activeStepCount, MidpointRounding.AwayFromZero)
            : legacyProgressPercentage;
        var canSubmitFinalProject = isHiredFreelancer
            && activeStepCount == 0
            && canProceedUnderContract
            && !job.FinalSubmittedAtUtc.HasValue
            && job.Status != JobRequestStatus.Cancelled
            && latestProgressPercentage == 100;
        var paymentsReadyForCompletion = await ProjectCompletion.HasVerifiedPaymentsForPlanAsync(
            db, job.JobRequestId, job.PaymentPlan ?? ProjectPaymentPlan.FullProject);
        var projectIsComplete = (isOwner || isHiredFreelancer)
            && await ProjectCompletion.IsCompleteAsync(db, job.JobRequestId);
        var projectReviews = projectIsComplete
            ? await db.Reviews.AsNoTracking()
                .Where(review => review.JobRequestId == job.JobRequestId)
                .Include(review => review.Author)
                .OrderBy(review => review.AuthorUserId)
                .ToListAsync()
            : [];

        var isServiceInviteRecipient = !isOwner
            && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var currentViewerId)
            && job.ServiceOrderInvitation?.FreelancerId == currentViewerId
            && job.ServiceOrderInvitation.Status == ServiceOrderInvitationStatus.Pending;

        return new JobRequestDetailsViewModel
        {
            Job = job,
            CurrentContract = currentContract,
            CanProceedUnderContract = canProceedUnderContract,
            Proposals = proposals,
            CurrentProposal = existingProposal,
            ServiceInvitation = job.ServiceOrderInvitation,
            IsServiceInvitationFreelancer = !isOwner && job.ServiceOrderInvitation?.FreelancerId ==
                (int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var viewerId) ? viewerId : -1),
            ServiceInvitationAcceptForm = new ServiceInvitationAcceptFormModel { JobRequestId = job.JobRequestId },
            IsOwner = isOwner,
            IsHiredFreelancer = isHiredFreelancer,
            Milestones = milestones,
            JobDetails = jobDetails,
            Attachments = isOwner || isHiredFreelancer || isServiceInviteRecipient || existingProposal is not null
                ? await db.JobRequestAttachments.AsNoTracking().Where(item => item.JobRequestId == job.JobRequestId).Include(item => item.PrivateFile).ToListAsync()
                : [],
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
            ProjectReviews = projectReviews,
            ProjectSubmissionForm = new ProjectSubmissionFormModel { JobRequestId = job.JobRequestId },
            CanReviewProject = isOwner && projectIsComplete && !projectReviews.Any(review => review.AuthorUserId == job.CustomerId),
            CanSubmitFinalProject = canSubmitFinalProject,
            CanApproveProject = isOwner
                && canProceedUnderContract
                && paymentsReadyForCompletion
                && allApprovedStepsHaveEvidence
                && !job.ProjectApprovedAtUtc.HasValue
                && (activeStepCount > 0
                    ? allActiveStepsApproved
                    : job.FinalSubmittedAtUtc.HasValue
                        && (jobDetails is null || latestProgressPercentage == 100)),
            ProjectIsComplete = projectIsComplete,
            CanSubmitProposal = !isOwner
                && User.IsInRole(nameof(UserRole.Freelancer))
                && job.Status == JobRequestStatus.Open
                && job.ServiceOrderInvitation is null
                && existingProposal is null,
            ProposalForm = new JobProposalFormModel
            {
                JobRequestId = job.JobRequestId,
                EstimatedDays = 7
            }
        };
    }

    private async Task ValidateProposalSupportingFilesAsync(
        IReadOnlyCollection<IFormFile>? uploads, string modelField, CancellationToken token)
    {
        var files = (uploads ?? Array.Empty<IFormFile>()).Where(file => file is not null && file.Length > 0).ToList();
        if (files.Count > 5)
            ModelState.AddModelError(modelField, "Upload no more than five supporting files.");
        foreach (var file in files.Take(5))
        {
            var extension = Path.GetExtension(Path.GetFileName(file.FileName));
            if (!new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".gif" }
                .Contains(extension, StringComparer.OrdinalIgnoreCase))
            {
                ModelState.AddModelError(modelField, $"{file.FileName}: only PDF and image files (JPG, PNG, WebP, GIF) are accepted.");
                continue;
            }
            if (file.Length > 10L * 1024 * 1024)
            {
                ModelState.AddModelError(modelField, $"{file.FileName}: each supporting file must be 10 MB or smaller.");
                continue;
            }
            if (!await HasAllowedSupportingFileSignatureAsync(file, extension, token))
                ModelState.AddModelError(modelField, $"{file.FileName}: the file content does not match a supported PDF or image format.");
        }
    }

    private static async Task<bool> HasAllowedSupportingFileSignatureAsync(IFormFile file, string extension, CancellationToken token)
    {
        await using var stream = file.OpenReadStream();
        var header = new byte[12];
        var read = await stream.ReadAsync(header.AsMemory(0, header.Length), token);
        var ext = extension.ToLowerInvariant();
        return ext switch
        {
            ".pdf" => read >= 5 && header[0] == 0x25 && header[1] == 0x50 && header[2] == 0x44 && header[3] == 0x46 && header[4] == 0x2D,
            ".jpg" or ".jpeg" => read >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".png" => read >= 8 && header.Take(8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ".webp" => read >= 12 && System.Text.Encoding.ASCII.GetString(header, 0, 4) == "RIFF"
                && System.Text.Encoding.ASCII.GetString(header, 8, 4) == "WEBP",
            ".gif" => read >= 6 && (System.Text.Encoding.ASCII.GetString(header, 0, 6) is "GIF87a" or "GIF89a"),
            _ => false
        };
    }

    private async Task SaveProposalSupportingFilesAsync(
        JobProposal proposal, int ownerUserId, IEnumerable<IFormFile> uploads,
        ICollection<PrivateFile> savedFiles, CancellationToken token)
    {
        foreach (var upload in (uploads ?? Array.Empty<IFormFile>()).Where(file => file is not null && file.Length > 0))
        {
            var saved = await privateFiles.SaveAsync(upload, ownerUserId, 10L * 1024 * 1024, token);
            savedFiles.Add(saved);
            db.PrivateFiles.Add(saved);
            proposal.Attachments.Add(new JobProposalAttachment { JobProposal = proposal, PrivateFile = saved });
        }
    }

    private static bool CanManageJobSteps(JobRequest job) =>
        job.HiredFreelancerId.HasValue
        && job.Status != JobRequestStatus.Cancelled
        && !job.FinalSubmittedAtUtc.HasValue
        && !job.ProjectApprovedAtUtc.HasValue;

    private static bool CanEditJobStep(JobRequest job, ProjectMilestone step) =>
        CanManageJobSteps(job)
        && step.Status is not (MilestoneStatus.Completed or MilestoneStatus.Approved or MilestoneStatus.Cancelled);

    private bool TryGetUserId(out int userId)
    {
        return int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
