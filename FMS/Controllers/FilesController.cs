using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize]
public sealed class FilesController(DB db, PrivateFileStorage storage) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Download(int id, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var file = await db.PrivateFiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.PrivateFileId == id, token);
        if (file is null)
            return NotFound();

        var allowed = file.OwnerUserId == userId
            || User.IsAdministrator()
            || await db.Portfolios.AnyAsync(item => item.AttachmentFileId == id
                && item.FreelancerProfile.User.AccountStatus == AccountStatus.Active, token)
            || await db.JobProposals.AnyAsync(item => item.ResumeFileId == id
                && item.JobRequest.CustomerId == userId, token)
            || await db.ProjectSubmissions.AnyAsync(item => item.PrivateFileId == id
                && (item.JobRequest.CustomerId == userId || item.JobRequest.HiredFreelancerId == userId), token)
            || await db.JobDetailsReferences.AnyAsync(item => item.PrivateFileId == id
                && (item.JobDetails.JobRequest.CustomerId == userId
                    || item.JobDetails.JobRequest.HiredFreelancerId == userId), token)
            || await db.ProgressUpdates.AnyAsync(item => item.ProofFileId == id
                && (item.FreelancerId == userId
                    || item.Status == ProgressUpdateStatus.Submitted
                        && (item.JobDetails.JobRequest.CustomerId == userId
                            || item.JobDetails.JobRequest.HiredFreelancerId == userId)), token);
        if (!allowed)
            return NotFound();

        try
        {
            return File(storage.OpenRead(file), file.ContentType, file.OriginalFileName,
                enableRangeProcessing: file.ContentType == "video/mp4");
        }
        catch (FileNotFoundException)
        {
            return NotFound();
        }
    }
}
