using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

public sealed class FilesController(DB db, PrivateFileStorage storage) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Download(int id, CancellationToken token)
    {
        var hasUser = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId);

        var file = await db.PrivateFiles.AsNoTracking()
            .SingleOrDefaultAsync(item => item.PrivateFileId == id, token);
        if (file is null)
            return NotFound();

        var isOwner = hasUser && file.OwnerUserId == userId;
        var isAdmin = hasUser && User.IsAdministrator();
        var publicCv = await db.FreelancerProfiles.AnyAsync(profile =>
            profile.ResumeFileId == id && profile.ResumeIsPublic
            && profile.User.AccountStatus == AccountStatus.Active, token);
        var publicSupportedFile = await db.FreelancerProfileAttachments.AnyAsync(attachment =>
            attachment.PrivateFileId == id
            && attachment.FreelancerProfile.User.AccountStatus == AccountStatus.Active, token);
        var hiredCustomer = hasUser && await db.FreelancerProfiles.AnyAsync(profile =>
            profile.ResumeFileId == id && db.JobRequests.Any(job => job.HiredFreelancerId == profile.FreelancerId
                && job.CustomerId == userId && job.Contracts.Any(contract =>
                    contract.ClientAcceptedAtUtc.HasValue && contract.FreelancerAcceptedAtUtc.HasValue)), token);
        var allowed = isOwner || isAdmin || publicCv || publicSupportedFile || hiredCustomer
            || hasUser && await db.Portfolios.AnyAsync(item => item.AttachmentFileId == id
                && item.FreelancerProfile.User.AccountStatus == AccountStatus.Active, token)
            || hasUser && await db.JobProposals.AnyAsync(item => item.ResumeFileId == id
                && item.JobRequest.CustomerId == userId, token)
            || hasUser && await db.JobProposalAttachments.AnyAsync(item => item.PrivateFileId == id
                && (item.JobProposal.FreelancerId == userId || item.JobProposal.JobRequest.CustomerId == userId), token)
            || hasUser && await db.ProjectSubmissions.AnyAsync(item => item.PrivateFileId == id
                && (item.JobRequest.CustomerId == userId || item.JobRequest.HiredFreelancerId == userId), token)
            || hasUser && await db.JobDetailsReferences.AnyAsync(item => item.PrivateFileId == id
                && (item.JobDetails.JobRequest.CustomerId == userId
                    || item.JobDetails.JobRequest.HiredFreelancerId == userId), token)
            || hasUser && await db.ProgressUpdates.AnyAsync(item => item.ProofFileId == id
                && (item.FreelancerId == userId
                    || item.Status == ProgressUpdateStatus.Submitted
                        && (item.JobDetails.JobRequest.CustomerId == userId
                            || item.JobDetails.JobRequest.HiredFreelancerId == userId)), token)
            || hasUser && await db.JobRequestAttachments.AnyAsync(item => item.PrivateFileId == id
                && (item.JobRequest.CustomerId == userId
                    || item.JobRequest.HiredFreelancerId == userId
                    || db.JobProposals.Any(proposal => proposal.JobRequestId == item.JobRequestId && proposal.FreelancerId == userId)
                    || db.ServiceOrderInvitations.Any(invitation => invitation.JobRequestId == item.JobRequestId
                        && invitation.FreelancerId == userId
                        && invitation.Status == ServiceOrderInvitationStatus.Pending)), token);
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
