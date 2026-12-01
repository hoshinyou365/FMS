using System.Security.Claims;
using System.Data;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
public sealed class ProjectProgressController(
    DB db,
    NotificationService notifications,
    PrivateFileStorage privateFiles) : Controller
{
    private const long MaxUploadBytes = 10L * 1024 * 1024;
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".docx", ".zip"
    };

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(52 * 1024 * 1024)]
    public async Task<IActionResult> SaveJobDetails(JobDetailsFormModel model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await ParticipantJobAsync(model.JobRequestId, userId, token);
        if (job is null || job.CustomerId != userId)
            return NotFound();
        if (!await CanWorkUnderCurrentContractAsync(job.JobRequestId, token))
            return Conflict("Both parties, including the freelancer, must accept the current contract before job details can be sent.");
        if (job.Status == JobRequestStatus.Cancelled || job.FinalSubmittedAtUtc.HasValue || job.ProjectApprovedAtUtc.HasValue)
            return Conflict("Job details cannot be changed after cancellation or final project submission.");

        var uploads = model.ReferenceFiles.Where(file => file.Length > 0).ToList();
        if (uploads.Count > 5)
            ModelState.AddModelError(nameof(model.ReferenceFiles), "Upload no more than five reference files at a time.");
        foreach (var upload in uploads)
        {
            var fileName = Path.GetFileName(upload.FileName);
            if (!AllowedExtensions.Contains(Path.GetExtension(Path.GetFileName(upload.FileName))))
                ModelState.AddModelError(nameof(model.ReferenceFiles), $"{upload.FileName} is not a supported file type.");
            if (upload.Length > MaxUploadBytes)
                ModelState.AddModelError(nameof(model.ReferenceFiles), $"{upload.FileName} exceeds the 10 MB file size limit.");
            if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255 || fileName.Any(char.IsControl))
                ModelState.AddModelError(nameof(model.ReferenceFiles), "A reference file name is invalid or too long.");
        }
        if (model.DeadlineUtc.HasValue && model.DeadlineUtc.Value.Date < DateTime.UtcNow.Date)
            ModelState.AddModelError(nameof(model.DeadlineUtc), "The deadline cannot be in the past.");
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await db.JobRequests.AnyAsync(item => item.JobRequestId == job.JobRequestId
                && item.CustomerId == userId
                && item.HiredFreelancerId.HasValue
                && item.Status != JobRequestStatus.Cancelled
                && item.FinalSubmittedAtUtc == null
                && item.ProjectApprovedAtUtc == null, token)
            || !await CanWorkUnderCurrentContractAsync(job.JobRequestId, token))
            return Conflict("Job details can only be changed while the project and current contract are active.");

        var details = await db.JobDetails
            .Include(item => item.ReferenceFiles)
                .ThenInclude(reference => reference.PrivateFile)
            .SingleOrDefaultAsync(item => item.JobRequestId == job.JobRequestId, token);
        var existingReferenceCount = details?.ReferenceFiles
            .Count(reference => !model.RemoveReferenceIds.Contains(reference.JobDetailsReferenceId)) ?? 0;
        if (existingReferenceCount + uploads.Count > 5)
            return BadRequest("A project can have no more than five reference files.");
        var isNewDetails = details is null;
        var now = DateTime.UtcNow;
        if (details is null)
        {
            details = new JobDetails
            {
                JobRequestId = job.JobRequestId,
                JobTitle = model.JobTitle.Trim(),
                Description = model.Description.Trim(),
                Requirements = model.Requirements.Trim(),
                Deliverables = model.Deliverables.Trim(),
                DeadlineUtc = model.DeadlineUtc,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.JobDetails.Add(details);
        }
        else
        {
            details.JobTitle = model.JobTitle.Trim();
            details.Description = model.Description.Trim();
            details.Requirements = model.Requirements.Trim();
            details.Deliverables = model.Deliverables.Trim();
            details.DeadlineUtc = model.DeadlineUtc;
            details.UpdatedAtUtc = now;
            foreach (var reference in details.ReferenceFiles
                .Where(reference => model.RemoveReferenceIds.Contains(reference.JobDetailsReferenceId)).ToList())
            {
                details.ReferenceFiles.Remove(reference);
                db.JobDetailsReferences.Remove(reference);
            }
        }

        foreach (var upload in uploads)
        {
            PrivateFile file;
            try
            {
                file = await privateFiles.SaveAsync(upload, userId, MaxUploadBytes, token);
            }
            catch (InvalidDataException exception)
            {
                return BadRequest(exception.Message);
            }

            db.PrivateFiles.Add(file);
            details.ReferenceFiles.Add(new JobDetailsReference { JobDetails = details, PrivateFile = file });
        }

        await db.SaveChangesAsync(token);
        var revision = await ProjectContractWorkflow.CreateJobDetailsAmendmentAsync(db, details, userId, token);
        await db.SaveChangesAsync(token);
        var recipients = new[] { job.CustomerId, job.HiredFreelancerId!.Value };
        await notifications.AddToUsersAsync(
            recipients,
            NotificationType.ProjectStatus,
            isNewDetails ? "Job details sent" : "Job details updated",
            $"Job details for “{job.Title}” were updated. Contract version {revision.Version} now requires both parties' acceptance.",
            $"job-details:contract:{revision.ProjectContractId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);

        TempData["ContractNotice"] = $"Job details were saved in contract version {revision.Version}. Both parties must accept the revised contract before work resumes.";
        return RedirectToAction("Workspace", "Jobs", new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> SaveProgress(ProgressUpdateFormModel model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var details = await db.JobDetails
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.JobDetailsId == model.JobDetailsId, token);
        if (details is null || details.JobRequest.HiredFreelancerId != userId)
            return NotFound();
        var job = details.JobRequest;
        if (job.Status == JobRequestStatus.Cancelled
            || job.FinalSubmittedAtUtc.HasValue
            || job.ProjectApprovedAtUtc.HasValue
            || !await CanWorkUnderCurrentContractAsync(job.JobRequestId, token))
            return Conflict("Progress can only be updated while the project and current contract are active.");

        if (!ModelState.IsValid)
            return BadRequest(ModelState);
        if (model.Submit && model.ProofFile is null && model.ProgressUpdateId is int existingId
            && !await db.ProgressUpdates.AnyAsync(update =>
                update.ProgressUpdateId == existingId
                && update.JobDetailsId == details.JobDetailsId
                && update.FreelancerId == userId
                && update.Status == ProgressUpdateStatus.Draft
                && update.ProofFileId.HasValue, token))
            return BadRequest("Attach proof before submitting this progress update.");
        if (model.Submit && model.ProofFile is null && model.ProgressUpdateId is null)
            return BadRequest("Attach proof before submitting this progress update.");
        if (model.ProofFile is not null
            && (!AllowedExtensions.Contains(Path.GetExtension(Path.GetFileName(model.ProofFile.FileName)))
                || model.ProofFile.Length > MaxUploadBytes
                || string.IsNullOrWhiteSpace(Path.GetFileName(model.ProofFile.FileName))
                || Path.GetFileName(model.ProofFile.FileName).Length > 255
                || Path.GetFileName(model.ProofFile.FileName).Any(char.IsControl)))
            return BadRequest("Choose a supported proof file no larger than 10 MB.");

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        if (!await db.JobRequests.AnyAsync(item => item.JobRequestId == job.JobRequestId
                && item.HiredFreelancerId == userId
                && item.Status != JobRequestStatus.Cancelled
                && item.FinalSubmittedAtUtc == null
                && item.ProjectApprovedAtUtc == null, token)
            || !await CanWorkUnderCurrentContractAsync(job.JobRequestId, token))
            return Conflict("The current project contract changed. Reload the workspace and try again.");

        var progress = model.ProgressUpdateId.HasValue
            ? await db.ProgressUpdates.SingleOrDefaultAsync(update =>
                update.ProgressUpdateId == model.ProgressUpdateId.Value
                && update.JobDetailsId == details.JobDetailsId
                && update.FreelancerId == userId
                && update.Status == ProgressUpdateStatus.Draft, token)
            : null;
        if (model.ProgressUpdateId.HasValue && progress is null)
            return NotFound();

        progress ??= new ProgressUpdate
        {
            JobDetailsId = details.JobDetailsId,
            FreelancerId = userId,
            Description = model.Description.Trim(),
            CreatedAtUtc = DateTime.UtcNow
        };
        progress.ProgressPercentage = model.ProgressPercentage;
        progress.Description = model.Description.Trim();
        progress.UpdatedAtUtc = DateTime.UtcNow;

        if (model.ProofFile is not null)
        {
            PrivateFile file;
            try
            {
                file = await privateFiles.SaveAsync(model.ProofFile, userId, MaxUploadBytes, token);
            }
            catch (InvalidDataException exception)
            {
                return BadRequest(exception.Message);
            }
            db.PrivateFiles.Add(file);
            progress.ProofFile = file;
        }

        if (model.Submit)
        {
            if (!progress.ProofFileId.HasValue && progress.ProofFile is null)
                return BadRequest("Attach proof before submitting this progress update.");
            progress.Status = ProgressUpdateStatus.Submitted;
            progress.SubmittedAtUtc = DateTime.UtcNow;
        }
        if (db.Entry(progress).State == EntityState.Detached)
            db.ProgressUpdates.Add(progress);

        if (model.Submit)
        {
            await notifications.AddAsync(
                job.CustomerId,
                NotificationType.ProjectProgress,
                "Project progress submitted",
                $"The freelancer submitted {progress.ProgressPercentage}% progress for “{job.Title}”.",
                $"progress-update:submitted:{details.JobDetailsId}:{progress.CreatedAtUtc.Ticks}",
                projectId: job.JobRequestId);
        }

        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        TempData["ProgressNotice"] = model.Submit ? "Progress update submitted to the client." : "Progress draft saved.";
        return RedirectToAction("Workspace", "Jobs", new { id = job.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteDraft(int id, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var progress = await db.ProgressUpdates
            .Include(item => item.JobDetails)
                .ThenInclude(details => details.JobRequest)
            .SingleOrDefaultAsync(item => item.ProgressUpdateId == id
                && item.FreelancerId == userId
                && item.Status == ProgressUpdateStatus.Draft, token);
        if (progress is null)
            return NotFound();

        db.ProgressUpdates.Remove(progress);
        await db.SaveChangesAsync(token);
        return RedirectToAction("Workspace", "Jobs", new { id = progress.JobDetails.JobRequestId });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveProject(int jobRequestId, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var job = await ParticipantJobAsync(jobRequestId, userId, token);
        if (job is null || job.CustomerId != userId || job.Status != JobRequestStatus.Closed)
            return NotFound();
        if (!await db.JobDetails.AnyAsync(details => details.JobRequestId == jobRequestId, token))
            return BadRequest("This project does not use Job Details & Progress Management.");
        if (!job.FinalSubmittedAtUtc.HasValue
            || !await CanWorkUnderCurrentContractAsync(jobRequestId, token)
            || !await ProjectCompletion.HasVerifiedPaymentsForPlanAsync(db, jobRequestId, job.PaymentPlan, token))
            return Conflict("The freelancer must submit 100% progress and all payments for the selected plan must be verified before completion approval.");

        job.ProjectApprovedAtUtc ??= DateTime.UtcNow;
        await db.SaveChangesAsync(token);
        await notifications.AddAsync(
            job.HiredFreelancerId!.Value,
            NotificationType.ProjectStatus,
            "Project completion approved",
            $"The client approved completion of “{job.Title}”.",
            $"project:approved:{job.JobRequestId}",
            projectId: job.JobRequestId);
        await db.SaveChangesAsync(token);
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, job.JobRequestId, token);
        TempData["ProgressNotice"] = "Project completion approved. The project record is now complete.";
        return RedirectToAction("Workspace", "Jobs", new { id = job.JobRequestId });
    }

    private async Task<JobRequest?> ParticipantJobAsync(int jobRequestId, int userId, CancellationToken token) =>
        await db.JobRequests.SingleOrDefaultAsync(job =>
            job.JobRequestId == jobRequestId
            && job.HiredFreelancerId.HasValue
            && (job.CustomerId == userId || job.HiredFreelancerId == userId), token);

    private async Task<bool> CanWorkUnderCurrentContractAsync(int jobRequestId, CancellationToken token)
    {
        var current = await db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => new { contract.ContractStatus, contract.FreelancerAcceptedAtUtc })
            .FirstOrDefaultAsync(token);
        return current is { ContractStatus: ProjectContractStatus.Active, FreelancerAcceptedAtUtc: not null };
    }

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
