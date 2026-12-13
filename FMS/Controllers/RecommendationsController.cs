using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Customer))]
[TypeFilter(typeof(RecommendationErrorFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class RecommendationsController(DB db, FreelancerRecommendationService recommendations,
    NotificationService notifications, TimeProvider clock) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(int id, CancellationToken cancellationToken)
    {
        var job = await OwnedOpenJob(id, cancellationToken);
        if (job is null) return NotFound();
        var form = RecommendationCriteria.FromJob(job);
        await PopulateCategories(form, cancellationToken);
        return View(new RecommendationPage(id, form));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Refine(int id, JobRequestFormModel form, CancellationToken cancellationToken)
    {
        var job = await OwnedOpenJob(id, cancellationToken);
        if (job is null) return NotFound();
        if (form.DeadlineUtc?.Date < clock.GetUtcNow().UtcDateTime.Date)
            ModelState.AddModelError(nameof(form.DeadlineUtc), "The deadline cannot be in the past.");
        if (form.CategoryId.HasValue && !await db.Categories.AnyAsync(category => category.CategoryId == form.CategoryId, cancellationToken))
            ModelState.AddModelError(nameof(form.CategoryId), "Choose an existing category.");
        if (!ModelState.IsValid)
        {
            await PopulateCategories(form, cancellationToken);
            return View("Index", new RecommendationPage(id, form));
        }
        RecommendationCriteria.Apply(form, job);
        await db.SaveChangesAsync(cancellationToken);
        TempData["RecommendationNotice"] = "Project requirements updated. Your matches now use the saved brief.";
        return RedirectToAction(nameof(Index), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    [EnableRateLimiting("recommendations")]
    public async Task<IActionResult> Results(int id, CancellationToken cancellationToken)
    {
        var job = await OwnedOpenJob(id, cancellationToken);
        if (job is null) return NotFound();
        return Json(await recommendations.RecommendAsync(id, RecommendationCriteria.FromJob(job), cancellationToken));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Invite(int id, int freelancerId, CancellationToken cancellationToken)
    {
        var job = await OwnedOpenJob(id, cancellationToken);
        if (job is null) return NotFound();
        var form = RecommendationCriteria.FromJob(job);
        var candidate = (await recommendations.CandidatesAsync(id, form, cancellationToken)).SingleOrDefault(item => item.Id == freelancerId);
        if (candidate is null || RecommendationEngine.Exclusion(form, candidate, clock.GetUtcNow().UtcDateTime.Date) is not null)
            return BadRequest(new { message = "This freelancer no longer meets the saved requirements. Refresh your recommendations." });
        if (candidate.HasProposal) return BadRequest(new { message = "This freelancer has already submitted a proposal. Review it on your project page." });
        await notifications.AddAsync(freelancerId, NotificationType.ProjectRequest, "Invitation to submit a proposal",
            $"You have been invited to review the project “{job.Title}” and submit a proposal.",
            $"recommendation:invite:{id}:{freelancerId}", projectId: id);
        try { await db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // The unique event key makes concurrent invitation clicks idempotent.
            db.ChangeTracker.Clear();
        }
        return Json(new { message = "Invitation sent. The freelancer can review your project and submit a proposal." });
    }

    private Task<JobRequest?> OwnedOpenJob(int id, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Task.FromResult<JobRequest?>(null);
        return db.JobRequests.SingleOrDefaultAsync(job => job.JobRequestId == id && job.CustomerId == userId
            && job.Status == JobRequestStatus.Open && job.HiredFreelancerId == null
            && job.ServiceOrderInvitation == null, token);
    }
    private async Task PopulateCategories(JobRequestFormModel form, CancellationToken token) =>
        form.Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync(token);
}

public sealed class RecommendationErrorFilter(ILogger<RecommendationErrorFilter> logger) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        if (!EnquiryErrorFilter.IsDatabaseError(context.Exception)) return;
        logger.LogWarning("Recommendation database operation failed ({FailureType}).", context.Exception.GetType().Name);
        context.Result = context.HttpContext.Request.Method == "GET" || context.RouteData.Values["action"]?.ToString() == "Refine"
            ? new ViewResult { ViewName = "~/Views/Recommendations/Error.cshtml", StatusCode = 503 }
            : new ObjectResult(new { message = "Recommendations are temporarily unavailable. Please try again." }) { StatusCode = 503 };
        context.ExceptionHandled = true;
    }
}
