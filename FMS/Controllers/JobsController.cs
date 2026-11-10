using System.Security.Claims;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer")]
public sealed class JobsController(DB db) : Controller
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
    public IActionResult Create()
    {
        return View(new JobRequestFormModel());
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(JobRequestFormModel model)
    {
        if (model.DeadlineUtc.HasValue
            && model.DeadlineUtc.Value.Date < DateTime.UtcNow.Date)
        {
            ModelState.AddModelError(nameof(model.DeadlineUtc), "The deadline cannot be in the past.");
        }

        if (!ModelState.IsValid)
        {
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

        db.JobRequests.Add(new JobRequest
        {
            CustomerId = userId,
            Title = model.Title.Trim(),
            Description = model.Description.Trim(),
            Budget = model.Budget,
            DeadlineUtc = model.DeadlineUtc,
            Status = JobRequestStatus.Open
        });

        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Index));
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

        if (model.DueDateUtc.HasValue
            && model.DueDateUtc.Value.Date < DateTime.UtcNow.Date)
        {
            ModelState.AddModelError(nameof(model.DueDateUtc), "The due date cannot be in the past.");
        }

        if (!ModelState.IsValid)
        {
            var viewModel = await BuildDetailsModelAsync(job, isOwner: true, isHiredFreelancer: false, existingProposal: null);
            viewModel.MilestoneForm = model;
            return View("Details", viewModel);
        }

        db.ProjectMilestones.Add(new ProjectMilestone
        {
            JobRequestId = job.JobRequestId,
            Title = model.Title.Trim(),
            Description = model.Description?.Trim(),
            DueDateUtc = model.DueDateUtc,
            Status = MilestoneStatus.Pending
        });

        await db.SaveChangesAsync();
        return RedirectToAction(nameof(Details), new { id = job.JobRequestId });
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
            || milestone.Status == MilestoneStatus.Cancelled)
        {
            return NotFound();
        }

        milestone.Status = model.Status;
        milestone.ProgressUpdate = model.ProgressUpdate.Trim();
        milestone.UpdatedAtUtc = DateTime.UtcNow;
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

        if (milestone.Status is MilestoneStatus.Completed or MilestoneStatus.Cancelled)
        {
            return BadRequest();
        }

        milestone.Status = MilestoneStatus.Cancelled;
        milestone.UpdatedAtUtc = DateTime.UtcNow;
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

        if (job.HiredFreelancerId is not null)
        {
            return BadRequest();
        }

        if (job.Status == JobRequestStatus.Cancelled && status != JobRequestStatus.Cancelled)
        {
            return BadRequest();
        }

        job.Status = status;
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
