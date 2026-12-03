using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Policy = AccessControl.Administrators)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminController(DB db, NotificationService notifications, AccountAdministrationService accounts, ILogger<AdminController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? roleFilter)
    {
        var users = db.Users.AsNoTracking();
        var normalizedSearch = search?.Trim();

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            users = users.Where(user => user.FullName.Contains(normalizedSearch)
                || user.Email.Contains(normalizedSearch));
        }

        if (roleFilter is nameof(UserRole.Customer) or nameof(UserRole.Freelancer) or nameof(UserRole.Admin) or nameof(UserRole.SuperAdmin))
        {
            var role = Enum.Parse<UserRole>(roleFilter);
            users = users.Where(user => user.Role == role);
        }
        else
        {
            roleFilter = "";
        }

        var model = new AdminDashboardViewModel
        {
            Search = normalizedSearch,
            RoleFilter = roleFilter,
            TotalAccounts = await db.Users.CountAsync(),
            CustomerCount = await db.Users.CountAsync(user => user.Role == UserRole.Customer),
            FreelancerCount = await db.Users.CountAsync(user => user.Role == UserRole.Freelancer),
            AdminCount = await db.Users.CountAsync(user => user.Role == UserRole.Admin),
            Accounts = await users.OrderByDescending(user => user.CreatedAtUtc).ToListAsync()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRole(int id, AccountRoleChange form, string? search, string? roleFilter, CancellationToken token)
    {
        if (!ModelState.IsValid) return BadRequest("Provide a role, a reason, and the current account version.");
        if (form.Role is not (UserRole.Customer or UserRole.Freelancer)) return Forbid();
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Forbid();
        try
        {
            var result = await accounts.ChangeAsync(actorId, id, form.Role, null, form.Reason, form.ExpectedVersion!.Value, token);
            if (!result.Succeeded) return StatusCode(result.StatusCode, result.Message);
            TempData["AdminMessage"] = result.Message;
        }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception))
        {
            logger.LogWarning("Account change failed for target {TargetId}; failure type {FailureType}.", id, exception.GetType().Name);
            TempData["AdminError"] = "The change could not be saved. Reload the account and try again.";
        }
        return RedirectToAction(nameof(Index), new { search, roleFilter });
    }

    [HttpGet]
    public async Task<IActionResult> Payments()
    {
        return View(new AdminProjectPaymentsViewModel
        {
            PendingPayments = await db.ProjectPayments
                .AsNoTracking()
                .Where(payment => payment.PaymentStatus == PaymentStatus.Pending)
                .Include(payment => payment.JobRequest)
                .Include(payment => payment.CustomerProfile)
                    .ThenInclude(profile => profile.User)
                .Include(payment => payment.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderBy(payment => payment.PaymentDateUtc)
                .ToListAsync()
        });
    }

    [HttpGet]
    public async Task<IActionResult> Projects(string? search, JobRequestStatus? status)
    {
        var jobs = db.JobRequests.AsNoTracking();
        search = search?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
            jobs = jobs.Where(job => job.Title.Contains(search) || job.Description.Contains(search));
        if (status.HasValue && Enum.IsDefined(status.Value))
            jobs = jobs.Where(job => job.Status == status.Value);
        else
            status = null;

        ViewData["Search"] = search;
        ViewData["Status"] = status;
        return View(await jobs
            .Include(job => job.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(job => job.HiredFreelancer).ThenInclude(profile => profile!.User)
            .Include(job => job.Proposals)
            .OrderByDescending(job => job.CreatedAtUtc)
            .Take(100)
            .ToListAsync());
    }

    [HttpGet]
    public async Task<IActionResult> ProjectDetails(int id)
    {
        var job = await db.JobRequests.AsNoTracking()
            .Include(item => item.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(item => item.HiredFreelancer).ThenInclude(profile => profile!.User)
            .SingleOrDefaultAsync(item => item.JobRequestId == id);
        if (job is null)
            return NotFound();

        return View(new AdminProjectDetailsViewModel
        {
            Job = job,
            Applications = await db.JobProposals.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .Include(item => item.ResumeFile)
                .OrderByDescending(item => item.SubmittedAtUtc)
                .ToListAsync(),
            Milestones = await db.ProjectMilestones.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .OrderBy(item => item.CreatedAtUtc).ToListAsync(),
            Payments = await db.ProjectPayments.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .OrderByDescending(item => item.PaymentDateUtc).ToListAsync(),
            Updates = await db.ProjectUpdates.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.Author).Include(item => item.Milestone)
                .OrderByDescending(item => item.CreatedAtUtc).ToListAsync(),
            Submissions = await db.ProjectSubmissions.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.PrivateFile)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .OrderByDescending(item => item.UploadedAtUtc).ToListAsync(),
            JobDetails = await db.JobDetails.AsNoTracking()
                .Where(item => item.JobRequestId == id)
                .Include(item => item.ReferenceFiles).ThenInclude(reference => reference.PrivateFile)
                .SingleOrDefaultAsync(),
            ProgressUpdates = await db.ProgressUpdates.AsNoTracking()
                .Where(item => item.JobDetails.JobRequestId == id)
                .Include(item => item.FreelancerProfile).ThenInclude(profile => profile.User)
                .Include(item => item.ProofFile)
                .OrderByDescending(item => item.CreatedAtUtc).ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyProjectPayment(int id, int attemptNumber)
    {
        var projectId = await db.ProjectPayments.Where(p => p.ProjectPaymentId == id)
            .Select(p => p.JobRequestId).SingleOrDefaultAsync();
        await using var transaction = await ProjectWrite.BeginAsync(db, projectId);
        var payment = await db.ProjectPayments
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id);
        if (payment is null)
        {
            return NotFound();
        }

        if (payment.AttemptNumber != attemptNumber || payment.PaymentStatus != PaymentStatus.Pending
            || string.IsNullOrWhiteSpace(payment.TransactionReference))
        {
            return BadRequest("Only pending payments with a transaction reference can be verified.");
        }

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId))
        {
            return Forbid();
        }

        payment.PaymentStatus = PaymentStatus.Successful;
        payment.VerifiedAtUtc = DateTime.UtcNow;
        payment.VerifiedByAdminId = adminId;
        // Record the 8% platform commission once per verified payment.
        if (!await db.PlatformCommissions.AnyAsync(item => item.ProjectPaymentId == payment.ProjectPaymentId))
        {
            var commission = decimal.Round(payment.Amount * 0.08m, 2, MidpointRounding.AwayFromZero);
            db.PlatformCommissions.Add(new PlatformCommission
            {
                ProjectPaymentId = payment.ProjectPaymentId,
                JobRequestId = payment.JobRequestId,
                FreelancerId = payment.FreelancerId,
                GrossAmount = payment.Amount,
                CommissionRate = 8m,
                CommissionAmount = commission,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();
        await ProjectContractWorkflow.MarkCompletedIfNeededAsync(db, payment.JobRequestId);
        await transaction.CommitAsync();

        TempData["AdminMessage"] = "Project payment verified; both project participants were notified.";
        return RedirectToAction(nameof(Payments));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectProjectPayment(int id, int attemptNumber)
    {
        var projectId = await db.ProjectPayments.Where(p => p.ProjectPaymentId == id)
            .Select(p => p.JobRequestId).SingleOrDefaultAsync();
        await using var transaction = await ProjectWrite.BeginAsync(db, projectId);
        var payment = await db.ProjectPayments
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id);
        if (payment is null)
        {
            return NotFound();
        }

        if (payment.AttemptNumber != attemptNumber || payment.PaymentStatus != PaymentStatus.Pending)
        {
            return BadRequest("Only pending payments can be rejected.");
        }

        payment.PaymentStatus = PaymentStatus.Failed;
        payment.VerifiedAtUtc = null;
        payment.VerifiedByAdminId = null;
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["AdminMessage"] = "Project payment marked as unverified; the client was notified.";
        return RedirectToAction(nameof(Payments));
    }
}
