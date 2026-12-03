using System.Security.Claims;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = AccessControl.ReviewRoles)]
[TypeFilter(typeof(ReviewErrorFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewsController(DB db, ILogger<ReviewsController> logger) : Controller
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ReviewFilter filter)
    {
        if (User.IsAdministrator()) return RedirectToAction(nameof(Moderation));
        var customer = User.IsInRole("Customer");
        IQueryable<Review> query;
        if (customer)
        {
            query = db.Reviews.Where(review => review.AuthorUserId == UserId && review.CustomerId == UserId);
        }
        else
        {
            var receivedReviews = ReviewQueries.Public(db.Reviews).Where(review =>
                (review.OrderItem != null && review.OrderItem.Service.FreelancerId == UserId)
                || (review.JobRequest != null && review.JobRequest.HiredFreelancerId == UserId));
            var authoredProjectReviews = db.Reviews.Where(review =>
                review.JobRequestId.HasValue && review.AuthorUserId == UserId);
            query = receivedReviews.Concat(authoredProjectReviews);
        }

        var page = await ReviewQueries.PageAsync(query, filter, "/Reviews", customerActions: customer);
        page.CurrentUserId = UserId;
        return View(page);
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpGet]
    public async Task<IActionResult> Eligible(int page = 1)
    {
        var isFreelancer = User.IsInRole("Freelancer");
        var orders = isFreelancer
            ? db.Orders.AsNoTracking().Where(_ => false)
            : db.Orders.AsNoTracking().Where(order => order.CustomerId == UserId && order.OrderStatus == OrderStatus.Completed
                && order.OrderItems.Any(item => item.Service.FreelancerId != UserId)
                && !db.Reviews.Any(review => review.OrderId == order.OrderId));
        var pages = Math.Max(1, (int)Math.Ceiling(await orders.CountAsync() / 10d));
        page = Math.Clamp(page, 1, pages);
        var candidates = await db.JobRequests.AsNoTracking()
            .Where(job => (isFreelancer ? job.HiredFreelancerId == UserId : job.CustomerId == UserId)
                && job.Status == JobRequestStatus.Closed
                && !db.Reviews.Any(review => review.JobRequestId == job.JobRequestId && review.AuthorUserId == UserId))
            .Include(job => job.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(job => job.HiredFreelancer).ThenInclude(profile => profile!.User)
            .OrderByDescending(job => job.HiredAtUtc)
            .Take(100)
            .ToListAsync();
        var completeProjects = new List<JobRequest>();
        foreach (var project in candidates)
            if (await ProjectCompletion.IsCompleteAsync(db, project.JobRequestId))
                completeProjects.Add(project);
        return View(new EligibleReviewPage
        {
            Page = page, Pages = pages, CustomerId = UserId,
            IsFreelancer = isFreelancer,
            Projects = completeProjects,
            Orders = await orders.Include(order => order.OrderItems).ThenInclude(item => item.Service)
                .OrderByDescending(order => order.OrderId).Skip((page - 1) * 10).Take(10).ToListAsync()
        });
    }

    private Task<OrderItem?> PurchasedItem(int itemId) => db.OrderItems.AsNoTracking().Include(item => item.Order)
        .Include(item => item.Service).SingleOrDefaultAsync(item => item.OrderItemId == itemId && item.Order.CustomerId == UserId);
    private bool EligibleItem(OrderItem item) => item.Order.OrderStatus == OrderStatus.Completed && item.Service.FreelancerId != UserId;

    [Authorize(Roles = "Customer"), HttpGet]
    public async Task<IActionResult> Create(int orderItemId)
    {
        var item = await PurchasedItem(orderItemId);
        if (item is null) return Unavailable();
        if (!EligibleItem(item)) return Unavailable("Only completed purchases from another freelancer can be reviewed.", 400);
        if (await db.Reviews.AnyAsync(review => review.OrderId == item.OrderId)) return Notice("This order already has a review.");
        return View("Form", new ReviewFormPage { Item = item });
    }

    [Authorize(Roles = "Customer"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(int orderItemId, ReviewInput form)
    {
        var item = await PurchasedItem(orderItemId);
        if (item is null) return Unavailable();
        Validate(form);
        if (!EligibleItem(item)) ModelState.AddModelError("", "This purchase is not eligible. Orders must be completed and cannot be your own service.");
        if (await db.Reviews.AnyAsync(review => review.OrderId == item.OrderId)) ModelState.AddModelError("", "This order already has a review.");
        if (!ModelState.IsValid) return View("Form", new ReviewFormPage { Item = item, Form = form });
        db.Reviews.Add(new Review { OrderId = item.OrderId, OrderItemId = item.OrderItemId, CustomerId = UserId, AuthorUserId = UserId,
            Rating = form.Rating!.Value, Title = form.Title.Trim(), Comment = form.Comment.Trim(), ReviewDate = DateTime.UtcNow });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        { ModelState.AddModelError("", "This order already has a review. Open My reviews to see it."); }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
        if (!ModelState.IsValid) return View("Form", new ReviewFormPage { Item = item, Form = form });
        return Success("Your review was saved. Thank you for sharing your experience.");
    }

    private Task<JobRequest?> ReviewJob(int id)
    {
        var isCustomer = User.IsInRole("Customer");
        return db.JobRequests.AsNoTracking()
            .Include(job => job.CustomerProfile).ThenInclude(profile => profile.User)
            .Include(job => job.HiredFreelancer).ThenInclude(profile => profile!.User)
            .SingleOrDefaultAsync(job => job.JobRequestId == id
                && (isCustomer ? job.CustomerId == UserId : job.HiredFreelancerId == UserId));
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpGet]
    public async Task<IActionResult> CreateProject(int jobRequestId)
    {
        var job = await ReviewJob(jobRequestId);
        if (job is null || !await ProjectCompletion.IsCompleteAsync(db, jobRequestId))
            return Unavailable("Only completed projects are eligible for a review.", 400);
        if (await db.Reviews.AnyAsync(review => review.JobRequestId == jobRequestId && review.AuthorUserId == UserId))
            return Notice("You already reviewed this project.");
        return View("ProjectForm", new ProjectReviewFormPage { Job = job, IsFreelancerReview = User.IsInRole("Freelancer") });
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateProject(int jobRequestId, ReviewInput form)
    {
        var job = await ReviewJob(jobRequestId);
        if (job is null)
            return Unavailable();
        Validate(form);
        if (!await ProjectCompletion.IsCompleteAsync(db, jobRequestId))
            ModelState.AddModelError("", "This project is not complete and eligible for review.");
        if (await db.Reviews.AnyAsync(review => review.JobRequestId == jobRequestId && review.AuthorUserId == UserId))
            ModelState.AddModelError("", "You already reviewed this project.");
        if (!ModelState.IsValid)
            return View("ProjectForm", new ProjectReviewFormPage { Job = job, IsFreelancerReview = User.IsInRole("Freelancer"), Form = form });

        db.Reviews.Add(new Review
        {
            JobRequestId = jobRequestId,
            CustomerId = job.CustomerId,
            AuthorUserId = UserId,
            Rating = form.Rating!.Value,
            Title = form.Title.Trim(),
            Comment = form.Comment.Trim(),
            ReviewDate = DateTime.UtcNow
        });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        { ModelState.AddModelError("", "You already reviewed this project."); }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
        if (!ModelState.IsValid)
            return View("ProjectForm", new ProjectReviewFormPage { Job = job, IsFreelancerReview = User.IsInRole("Freelancer"), Form = form });
        TempData["ProgressNotice"] = "Your project review was saved.";
        return RedirectToAction("Workspace", "Jobs", new { id = jobRequestId });
    }

    private Task<Review?> OwnedReview(int id)
    {
        var isCustomer = User.IsInRole("Customer");
        return db.Reviews.Include(review => review.Order).Include(review => review.JobRequest)
            .Include(review => review.OrderItem).ThenInclude(item => item!.Order)
            .Include(review => review.OrderItem).ThenInclude(item => item!.Service)
            .SingleOrDefaultAsync(review => review.ReviewId == id && review.AuthorUserId == UserId
                && ((review.Order != null && isCustomer && review.Order.CustomerId == UserId)
                    || (review.JobRequest != null
                        && (review.JobRequest.CustomerId == UserId || review.JobRequest.HiredFreelancerId == UserId))));
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var review = await OwnedReview(id);
        if (review is null) return Unavailable();
        if (review.JobRequestId is int jobRequestId)
        {
            if (!await ProjectCompletion.IsCompleteAsync(db, jobRequestId)) return Unavailable("This project is no longer eligible for review editing.", 400);
            var job = await ReviewJob(jobRequestId);
            return View("ProjectForm", new ProjectReviewFormPage { Id = id, Job = job!,
                IsFreelancerReview = review.AuthorUserId != review.CustomerId, Form = new ReviewInput
            { Rating = review.Rating, Title = review.Title, Comment = review.Comment ?? "", RowVersion = Convert.ToBase64String(review.RowVersion) } });
        }
        if (!User.IsInRole("Customer"))
            return Unavailable();
        if (review.OrderItem is null || !EligibleItem(review.OrderItem)) return Unavailable("This order is no longer eligible for review editing.", 400);
        return View("Form", new ReviewFormPage { Id = id, Item = review.OrderItem, Form = new ReviewInput
        { Rating = review.Rating, Title = review.Title, Comment = review.Comment ?? "", RowVersion = Convert.ToBase64String(review.RowVersion) } });
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ReviewInput form)
    {
        var review = await OwnedReview(id);
        if (review is null) return Unavailable();
        Validate(form);
        Version(review, form.RowVersion);
        if (review.JobRequestId is int jobRequestId)
        {
            if (!await ProjectCompletion.IsCompleteAsync(db, jobRequestId))
                ModelState.AddModelError("", "This project is no longer eligible for review editing.");
        }
        else if (!User.IsInRole("Customer"))
        {
            return Unavailable();
        }
        else if (review.OrderItem is null || !EligibleItem(review.OrderItem))
            ModelState.AddModelError("", "This order is no longer eligible for review editing.");
        if (ModelState.IsValid)
        {
            review.Rating = form.Rating!.Value; review.Title = form.Title.Trim(); review.Comment = form.Comment.Trim();
            review.UpdatedAtUtc = DateTime.UtcNow;
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { ReviewConflict(); }
            catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
        }
        if (!ModelState.IsValid)
        {
            if (review.JobRequestId is int projectId)
                return View("ProjectForm", new ProjectReviewFormPage { Id = id, Job = (await ReviewJob(projectId))!,
                    IsFreelancerReview = review.AuthorUserId != review.CustomerId, Form = form });
            return View("Form", new ReviewFormPage { Id = id, Item = review.OrderItem!, Form = form });
        }
        return Success(review.IsHidden ? "Your review was updated. It remains hidden until an admin restores it." : "Your review was updated.");
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var review = await OwnedReview(id);
        return review is null ? Unavailable() : View(review);
    }

    [Authorize(Roles = "Customer,Freelancer"), HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id, string? rowVersion)
    {
        var review = await OwnedReview(id);
        if (review is null) return Unavailable();
        Version(review, rowVersion);
        if (ModelState.IsValid)
        {
            review.DeletedAtUtc = DateTime.UtcNow;
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { ReviewConflict(); }
            catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
        }
        return !ModelState.IsValid ? View("Delete", review) : Success("Your review was deleted and removed from public ratings.");
    }

    [Authorize(Policy = AccessControl.Administrators), HttpGet]
    public async Task<IActionResult> Moderation([FromQuery] ReviewFilter filter) => View("Index",
        await ReviewQueries.PageAsync(db.Reviews, filter, "/Reviews/Moderation", adminActions: true));

    private Task<Review?> ForModeration(int id) => db.Reviews.Include(review => review.Author)
        .Include(review => review.CustomerProfile).ThenInclude(profile => profile.User)
        .Include(review => review.OrderItem).ThenInclude(item => item!.Service)
        .Include(review => review.JobRequest).ThenInclude(job => job!.HiredFreelancer).ThenInclude(profile => profile!.User)
        .Include(review => review.Moderations.OrderByDescending(entry => entry.ModeratedAtUtc).ThenByDescending(entry => entry.ReviewModerationId))
        .ThenInclude(entry => entry.Admin).SingleOrDefaultAsync(review => review.ReviewId == id);

    [Authorize(Policy = AccessControl.Administrators), HttpGet]
    public async Task<IActionResult> Moderate(int id)
    {
        var review = await ForModeration(id);
        return review is null ? Unavailable() : View(new ReviewModerationPage { Review = review,
            Form = new ModerationInput { Hide = !review.IsHidden, RowVersion = Convert.ToBase64String(review.RowVersion) } });
    }

    [Authorize(Policy = AccessControl.Administrators), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Moderate(int id, ModerationInput form)
    {
        var review = await ForModeration(id);
        if (review is null) return Unavailable();
        form.Reason ??= "";
        if (form.Reason.Trim().Length < 5) ModelState.AddModelError(nameof(form.Reason), "Give a reason with at least 5 characters.");
        Version(review, form.RowVersion);
        if (ModelState.IsValid && review.IsHidden == form.Hide) return Success("The review already has this visibility.", true);
        if (ModelState.IsValid)
        {
            var originalVisibility = review.IsHidden;
            var entry = new ReviewModeration { Review = review, AdminId = UserId, Hidden = form.Hide,
                Reason = form.Reason.Trim(), ModeratedAtUtc = DateTime.UtcNow };
            review.IsHidden = form.Hide;
            db.ReviewModerations.Add(entry);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { ReviewConflict(); }
            catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
            if (!ModelState.IsValid)
            {
                review.Moderations.Remove(entry); review.IsHidden = originalVisibility;
                db.ChangeTracker.Clear();
            }
        }
        if (!ModelState.IsValid) return View(new ReviewModerationPage { Review = review, Form = form });
        return Success(form.Hide ? "Review hidden. Public ratings have been updated." : "Review restored. Public ratings have been updated.", true);
    }

    private void Validate(ReviewInput form)
    {
        form.Title ??= ""; form.Comment ??= "";
        if (form.Title.Trim().Length < 3) ModelState.AddModelError(nameof(form.Title), "Enter a title with at least 3 characters.");
        if (form.Comment.Trim().Length < 10) ModelState.AddModelError(nameof(form.Comment), "Write at least 10 characters of feedback.");
    }
    private void Version(Review review, string? value)
    {
        var bytes = new byte[8];
        if (value is null || !Convert.TryFromBase64String(value, bytes, out var length) || length != 8 || !bytes.SequenceEqual(review.RowVersion))
        { ReviewConflict(); return; }
        db.Entry(review).Property(item => item.RowVersion).OriginalValue = bytes;
    }
    private void ReviewConflict() => ModelState.AddModelError("", "This review changed or the form expired. Copy your text, reload the page, and try again.");
    private void SaveError(Exception exception)
    {
        logger.LogError(exception, "Could not save review action for user {UserId}", UserId);
        ModelState.AddModelError("", "Your changes could not be saved. Your text is still here. Please try again.");
    }
    private IActionResult Unavailable(string message = "This review or purchase is unavailable to your account.", int status = 404)
    {
        Response.StatusCode = status; ViewData["ReviewError"] = message;
        return View("Error");
    }
    private IActionResult Notice(string message)
    { TempData["ReviewError"] = message; return RedirectToAction(nameof(Index)); }
    private IActionResult Success(string message, bool admin = false)
    { TempData["ReviewSuccess"] = message; return RedirectToAction(admin ? nameof(Moderation) : nameof(Index)); }
}
