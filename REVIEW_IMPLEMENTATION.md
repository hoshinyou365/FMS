# FMS review and rating implementation
The existing relationship is Review -> OrderItem -> Service -> FreelancerProfile -> User. Review.CustomerId refers to CustomerProfile.CustomerId, which is also the user ID. This implementation keeps those relationships and adds Review.OrderId with a composite foreign key proving that the selected item belongs to that order. A filtered unique index permits one active review per order; deleting a review frees that slot while preserving moderation history internally.
Only the purchasing customer may create, edit, or delete their feedback. Creation and editing require a completed order and a different freelancer. Admins only change visibility with an immutable moderation event. Public lists and calculations exclude hidden/deleted reviews, inactive services, and inactive/non-freelancer profiles. The legacy FreelancerProfile.Rating field is preserved but is not used as the displayed rating.
There was no application-wide shared layout or public freelancer controller. The new shared review layout reuses site.css, accounts.css, jobs.css, services.css, DM Sans, Manrope, and the existing colors. Cookie authentication and Program.cs are unchanged.

## Every new file
- FMS/Models/ReviewModeration.cs
- FMS/Models/ReviewModels.cs
- FMS/Services/ReviewQueries.cs
- FMS/Controllers/ReviewErrorFilter.cs
- FMS/Controllers/ReviewsController.cs
- FMS/Controllers/FreelancersController.cs
- FMS/Views/Shared/_ReviewLayout.cshtml
- FMS/Views/Shared/_ReviewList.cshtml
- FMS/Views/Reviews/Index.cshtml
- FMS/Views/Reviews/Eligible.cshtml
- FMS/Views/Reviews/Form.cshtml
- FMS/Views/Reviews/Delete.cshtml
- FMS/Views/Reviews/Moderate.cshtml
- FMS/Views/Reviews/Error.cshtml
- FMS/Views/Freelancers/Details.cshtml
- FMS/wwwroot/css/reviews.css
- FMS/Models/Migrations/20261116141339_ReviewAndRatingSystem.cs
- FMS/Models/Migrations/20261116141339_ReviewAndRatingSystem.Designer.cs
- tests/FMS.Enquiries.Checks/ReviewChecks.cs
- REVIEW_IMPLEMENTATION.md (this handoff document)
## Every modified file
- FMS/Models/DB.cs
- FMS/Models/ServiceForms.cs
- FMS/Controllers/ServicesController.cs
- FMS/Controllers/HomeController.cs
- FMS/Views/Services/Details.cshtml
- FMS/Views/Home/Index.cshtml
- FMS/Views/Account/Dashboard.cshtml
- FMS/Views/Admin/Index.cshtml
- FMS/Models/Migrations/DBModelSnapshot.cs
- tests/FMS.Enquiries.Checks/Program.cs
## Visual Studio Package Manager Console
The migration is already included. With this checkout, apply it once (or restart the app and let its existing MigrateAsync apply it):
```powershell
Update-Database -Context FMS.Models.DB -Project FMS -StartupProject FMS
```
When copying the implementation into a clean checkout without the supplied migration/metadata, generate the migration first with the following command, then use the supplied Up/Down migration body, including its legacy duplicate guard and OrderId backfill. Do not generate a second migration with the same name in this checkout:
```powershell
Add-Migration ReviewAndRatingSystem -Context FMS.Models.DB -Project FMS -StartupProject FMS -OutputDir Models/Migrations
Update-Database -Context FMS.Models.DB -Project FMS -StartupProject FMS
```
Legacy reviews retain their rating, comment, customer, date and service association. Existing reviews receive the title Customer review. If old orders already contain multiple item reviews, the migration stops before changing the schema; it never chooses feedback to delete. Resolve those records explicitly before retrying. Rolling back also stops if retained deleted reviews would conflict with the original unique item index.
## Access
- Customer dashboard: My reviews -> Review a completed order. Routes: /Reviews and /Reviews/Eligible.
- Freelancer dashboard: View customer reviews of my services. Route: /Reviews.
- Admin dashboard: Review moderation. Route: /Reviews/Moderation.
- Public service details display the review section and link to /Freelancers/Details/{id}.
No order-management UI existed in the supplied code. Eligible orders come from the actual Orders and OrderItems tables, not JobRequests or milestones. A completed job request alone does not create an eligible purchase.
## Tests actually run
The following commands passed. The isolated build had zero warnings/errors. The runner passed all 112 checks: 52 enquiry checks and 60 review checks. It used test-only header authentication, a separate HTTP server, and a uniquely named temporary LocalDB database, which it deleted afterward. The running app and FMS_DB were not restarted or migrated.
```powershell
dotnet build FMS.slnx --artifacts-path artifacts/review-validation --no-restore
dotnet run --project tests/FMS.Enquiries.Checks/FMS.Enquiries.Checks.csproj --artifacts-path artifacts/review-validation --no-restore
```
## Manual test checklist still to perform
- Sign in through real cookie authentication as a customer, freelancer and admin; confirm dashboard links and authorization.
- Use a completed purchased order; confirm pending/cancelled orders, another customer's purchases, and self-purchases cannot be reviewed.
- Submit 1 and 5 star reviews; verify title, feedback, ownership, duplicate prevention and deletion confirmation.
- Hide and restore a review with reasons; confirm the history, unchanged customer feedback, public list visibility and updated average/count/distribution.
- Test the star radio group with Tab and arrow keys, screen reader labels, mobile widths, and long text. Visual browser and assistive-technology tests were not available in this session.
- Restart the currently running application after the database update and confirm its normal startup and existing data.
## Complete new file contents
### FMS/Models/ReviewModeration.cs
```csharp
namespace FMS.Models;

public sealed class ReviewModeration
{
    public int ReviewModerationId { get; set; }
    public int ReviewId { get; set; }
    public int AdminId { get; set; }
    public bool Hidden { get; set; }
    public required string Reason { get; set; }
    public DateTime ModeratedAtUtc { get; set; }
    public Review Review { get; set; } = null!;
    public User Admin { get; set; } = null!;
}

```
### FMS/Models/ReviewModels.cs
```csharp
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.WebUtilities;

namespace FMS.Models;

public sealed class ReviewInput
{
    [Required(ErrorMessage = "Choose a star rating."), Range(1, 5, ErrorMessage = "Choose between 1 and 5 stars.")]
    public int? Rating { get; set; }
    [Required, StringLength(120, MinimumLength = 3)]
    public string Title { get; set; } = "";
    [Required, StringLength(2000, MinimumLength = 10)]
    public string Comment { get; set; } = "";
    public string RowVersion { get; set; } = "";
}

public sealed class ModerationInput
{
    public bool Hide { get; set; }
    [Required, StringLength(500, MinimumLength = 5)]
    public string Reason { get; set; } = "";
    [Required]
    public string RowVersion { get; set; } = "";
}

public sealed class ReviewFilter
{
    public string? Search { get; set; }
    public int? Rating { get; set; }
    public string Sort { get; set; } = "newest";
    public string Visibility { get; set; } = "all";
    public int Page { get; set; } = 1;
    public void Normalize()
    {
        Search = Search?.Trim();
        if (Search?.Length > 200) Search = Search[..200];
        if (Rating is < 1 or > 5) Rating = null;
        Sort = Sort == "highest" ? "highest" : "newest";
        Visibility = Visibility is "hidden" or "visible" ? Visibility : "all";
    }
}

public sealed class ReviewPage
{
    public ReviewFilter Filter { get; set; } = new();
    public string Path { get; set; } = "/Reviews";
    public bool CustomerActions { get; set; }
    public bool AdminActions { get; set; }
    public int Total { get; set; }
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / 10d));
    public int PublicCount { get; set; }
    public double? Average { get; set; }
    public Dictionary<int, int> Distribution { get; set; } = [];
    public IReadOnlyList<Review> Reviews { get; set; } = [];
    public string PageUrl(int page) => QueryHelpers.AddQueryString(Path, new Dictionary<string, string?>
    {
        ["search"] = Filter.Search, ["rating"] = Filter.Rating?.ToString(),
        ["sort"] = Filter.Sort, ["visibility"] = Filter.Visibility, ["page"] = page.ToString()
    });
}

public sealed class ReviewFormPage
{
    public int? Id { get; set; }
    public required OrderItem Item { get; set; }
    public ReviewInput Form { get; set; } = new();
}

public sealed class ReviewModerationPage
{
    public required Review Review { get; set; }
    public ModerationInput Form { get; set; } = new();
}

public sealed class EligibleReviewPage
{
    public IReadOnlyList<Order> Orders { get; set; } = [];
    public int Page { get; set; }
    public int Pages { get; set; }
    public int CustomerId { get; set; }
}

public sealed class FreelancerDetailsPage
{
    public required FreelancerProfile Profile { get; set; }
    public ReviewPage Reviews { get; set; } = new();
    public IReadOnlyList<Service> Services { get; set; } = [];
}

```
### FMS/Services/ReviewQueries.cs
```csharp
using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public static class ReviewQueries
{
    public static IQueryable<Review> Public(IQueryable<Review> reviews) => reviews.Where(review => !review.IsHidden
        && review.DeletedAtUtc == null && review.OrderItem.Service.ServiceStatus == ServiceStatus.Active
        && review.OrderItem.Service.FreelancerProfile.User.Role == UserRole.Freelancer
        && review.OrderItem.Service.FreelancerProfile.User.AccountStatus == AccountStatus.Active);

    public static async Task<ReviewPage> PageAsync(IQueryable<Review> source, ReviewFilter filter, string path,
        bool customerActions = false, bool adminActions = false)
    {
        filter.Normalize();
        var distribution = await Public(source).GroupBy(review => review.Rating)
            .Select(group => new { Rating = group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Rating, item => item.Count);
        var publicCount = distribution.Values.Sum();
        if (!string.IsNullOrEmpty(filter.Search))
        {
            var search = filter.Search;
            source = source.Where(review => review.Title.Contains(search) || (review.Comment != null && review.Comment.Contains(search))
                || review.CustomerProfile.User.FullName.Contains(search) || review.OrderItem.Service.ServiceTitle.Contains(search));
        }
        if (filter.Rating.HasValue) source = source.Where(review => review.Rating == filter.Rating.Value);
        if (adminActions && filter.Visibility != "all") source = source.Where(review => review.IsHidden == (filter.Visibility == "hidden"));
        var total = await source.CountAsync();
        filter.Page = Math.Clamp(filter.Page, 1, Math.Max(1, (int)Math.Ceiling(total / 10d)));
        var ordered = filter.Sort == "highest"
            ? source.OrderByDescending(review => review.Rating).ThenByDescending(review => review.ReviewDate).ThenByDescending(review => review.ReviewId)
            : source.OrderByDescending(review => review.ReviewDate).ThenByDescending(review => review.ReviewId);
        return new ReviewPage
        {
            Filter = filter, Path = path, Total = total, PublicCount = publicCount, Distribution = distribution,
            Average = publicCount == 0 ? null : distribution.Sum(item => item.Key * item.Value) / (double)publicCount,
            CustomerActions = customerActions, AdminActions = adminActions,
            Reviews = await ordered.AsNoTracking().Include(review => review.CustomerProfile).ThenInclude(profile => profile.User)
                .Include(review => review.OrderItem).ThenInclude(item => item.Service)
                .Skip((filter.Page - 1) * 10).Take(10).ToListAsync()
        };
    }
}

```
### FMS/Controllers/ReviewErrorFilter.cs
```csharp
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace FMS.Controllers;

public sealed class ReviewErrorFilter(ILogger<ReviewErrorFilter> logger) : IExceptionFilter, IAlwaysRunResultFilter
{
    public void OnException(ExceptionContext context)
    {
        if (!EnquiryErrorFilter.IsDatabaseError(context.Exception)) return;
        logger.LogError(context.Exception, "Review database operation failed");
        context.Result = Error(context, "Reviews are temporarily unavailable. Please try again shortly.", 503);
        context.ExceptionHandled = true;
    }
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not AntiforgeryValidationFailedResult) return;
        context.ModelState.Clear();
        context.Result = Error(context, "This form has expired. Your action was not processed. Open a fresh form and try again.", 400);
    }
    public void OnResultExecuted(ResultExecutedContext context) { }
    private static ViewResult Error(ActionContext context, string message, int status)
    {
        var data = new ViewDataDictionary(context.HttpContext.RequestServices.GetRequiredService<IModelMetadataProvider>(), context.ModelState);
        data["ReviewError"] = message;
        return new ViewResult { ViewName = "~/Views/Reviews/Error.cshtml", ViewData = data, StatusCode = status };
    }
}

```
### FMS/Controllers/ReviewsController.cs
```csharp
using System.Security.Claims;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = "Customer,Freelancer,Admin")]
[TypeFilter(typeof(ReviewErrorFilter))]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ReviewsController(DB db, ILogger<ReviewsController> logger) : Controller
{
    private int UserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;

    [HttpGet]
    public async Task<IActionResult> Index([FromQuery] ReviewFilter filter)
    {
        if (User.IsInRole("Admin")) return RedirectToAction(nameof(Moderation));
        var customer = User.IsInRole("Customer");
        var query = customer ? db.Reviews.Where(review => review.CustomerId == UserId)
            : ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem.Service.FreelancerId == UserId);
        return View(await ReviewQueries.PageAsync(query, filter, "/Reviews", customerActions: customer));
    }

    [Authorize(Roles = "Customer"), HttpGet]
    public async Task<IActionResult> Eligible(int page = 1)
    {
        var orders = db.Orders.AsNoTracking().Where(order => order.CustomerId == UserId && order.OrderStatus == OrderStatus.Completed
            && order.OrderItems.Any(item => item.Service.FreelancerId != UserId)
            && !db.Reviews.Any(review => review.OrderId == order.OrderId));
        var pages = Math.Max(1, (int)Math.Ceiling(await orders.CountAsync() / 10d));
        page = Math.Clamp(page, 1, pages);
        return View(new EligibleReviewPage
        {
            Page = page, Pages = pages, CustomerId = UserId,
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
        db.Reviews.Add(new Review { OrderId = item.OrderId, OrderItemId = item.OrderItemId, CustomerId = UserId,
            Rating = form.Rating!.Value, Title = form.Title.Trim(), Comment = form.Comment.Trim(), ReviewDate = DateTime.UtcNow });
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        { ModelState.AddModelError("", "This order already has a review. Open My reviews to see it."); }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
        if (!ModelState.IsValid) return View("Form", new ReviewFormPage { Item = item, Form = form });
        return Success("Your review was saved. Thank you for sharing your experience.");
    }

    private Task<Review?> OwnedReview(int id) => db.Reviews.Include(review => review.OrderItem).ThenInclude(item => item.Order)
        .Include(review => review.OrderItem).ThenInclude(item => item.Service)
        .SingleOrDefaultAsync(review => review.ReviewId == id && review.CustomerId == UserId && review.Order.CustomerId == UserId);

    [Authorize(Roles = "Customer"), HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var review = await OwnedReview(id);
        if (review is null) return Unavailable();
        if (!EligibleItem(review.OrderItem)) return Unavailable("This order is no longer eligible for review editing.", 400);
        return View("Form", new ReviewFormPage { Id = id, Item = review.OrderItem, Form = new ReviewInput
        { Rating = review.Rating, Title = review.Title, Comment = review.Comment ?? "", RowVersion = Convert.ToBase64String(review.RowVersion) } });
    }

    [Authorize(Roles = "Customer"), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, ReviewInput form)
    {
        var review = await OwnedReview(id);
        if (review is null) return Unavailable();
        Validate(form);
        Version(review, form.RowVersion);
        if (!EligibleItem(review.OrderItem)) ModelState.AddModelError("", "This order is no longer eligible for review editing.");
        if (ModelState.IsValid)
        {
            review.Rating = form.Rating!.Value; review.Title = form.Title.Trim(); review.Comment = form.Comment.Trim();
            review.UpdatedAtUtc = DateTime.UtcNow;
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { ReviewConflict(); }
            catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception)) { SaveError(exception); }
        }
        if (!ModelState.IsValid) return View("Form", new ReviewFormPage { Id = id, Item = review.OrderItem, Form = form });
        return Success(review.IsHidden ? "Your review was updated. It remains hidden until an admin restores it." : "Your review was updated.");
    }

    [Authorize(Roles = "Customer"), HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var review = await OwnedReview(id);
        return review is null ? Unavailable() : View(review);
    }

    [Authorize(Roles = "Customer"), HttpPost, ActionName("Delete"), ValidateAntiForgeryToken]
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

    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Moderation([FromQuery] ReviewFilter filter) => View("Index",
        await ReviewQueries.PageAsync(db.Reviews, filter, "/Reviews/Moderation", adminActions: true));

    private Task<Review?> ForModeration(int id) => db.Reviews.Include(review => review.CustomerProfile).ThenInclude(profile => profile.User)
        .Include(review => review.OrderItem).ThenInclude(item => item.Service)
        .Include(review => review.Moderations.OrderByDescending(entry => entry.ModeratedAtUtc).ThenByDescending(entry => entry.ReviewModerationId))
        .ThenInclude(entry => entry.Admin).SingleOrDefaultAsync(review => review.ReviewId == id);

    [Authorize(Roles = "Admin"), HttpGet]
    public async Task<IActionResult> Moderate(int id)
    {
        var review = await ForModeration(id);
        return review is null ? Unavailable() : View(new ReviewModerationPage { Review = review,
            Form = new ModerationInput { Hide = !review.IsHidden, RowVersion = Convert.ToBase64String(review.RowVersion) } });
    }

    [Authorize(Roles = "Admin"), HttpPost, ValidateAntiForgeryToken]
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

```
### FMS/Controllers/FreelancersController.cs
```csharp
using FMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[TypeFilter(typeof(ReviewErrorFilter))]
public sealed class FreelancersController(DB db) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
    {
        var profile = await db.FreelancerProfiles.AsNoTracking().Include(item => item.User)
            .SingleOrDefaultAsync(item => item.FreelancerId == id && item.User.Role == UserRole.Freelancer && item.User.AccountStatus == AccountStatus.Active);
        if (profile is null)
        {
            Response.StatusCode = 404; ViewData["ReviewError"] = "This freelancer profile is unavailable.";
            return View("~/Views/Reviews/Error.cshtml");
        }
        return View(new FreelancerDetailsPage
        {
            Profile = profile,
            Services = await db.Services.AsNoTracking().Where(service => service.FreelancerId == id && service.ServiceStatus == ServiceStatus.Active)
                .OrderByDescending(service => service.ServiceId).ToListAsync(),
            Reviews = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem.Service.FreelancerId == id), filter, $"/Freelancers/Details/{id}")
        });
    }
}

```
### FMS/Views/Shared/_ReviewLayout.cshtml
```cshtml
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="utf-8" /><meta name="viewport" content="width=device-width, initial-scale=1" />
    <title>@ViewData["Title"] &mdash; FMS</title>
    <link rel="preconnect" href="https://fonts.googleapis.com" /><link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
    <link href="https://fonts.googleapis.com/css2?family=DM+Sans:wght@400;500;600;700&family=Manrope:wght@400;500;600;700;800&display=swap" rel="stylesheet" />
    <link rel="stylesheet" href="/css/site.css" /><link rel="stylesheet" href="/css/accounts.css" />
    <link rel="stylesheet" href="/css/jobs.css" /><link rel="stylesheet" href="/css/services.css" /><link rel="stylesheet" href="/css/reviews.css" />
</head>
<body class="workspace-page review-page">
    <a class="review-skip" href="#review-main">Skip to content</a>
    <header class="workspace-header">
        <a class="wordmark" href="/" aria-label="FMS home">fms<span>.</span></a>
        <nav class="review-nav" aria-label="Marketplace"><a href="/Services">Services</a>
            @if (User.Identity?.IsAuthenticated == true) { <a href="/Reviews">@(User.IsInRole("Admin") ? "Moderate reviews" : "My reviews")</a><a href="/Account/Dashboard">Dashboard</a> }
            else { <a href="/Account/Login">Log in</a> }
        </nav>
        @if (User.Identity?.IsAuthenticated == true) { <form method="post" action="/Account/Logout">@Html.AntiForgeryToken()<button class="workspace-logout" type="submit">Log out</button></form> }
    </header>
    <main class="jobs-main review-main" id="review-main">
        @if (TempData["ReviewSuccess"] is string success) { <div class="review-notice" role="status">&#10003; @success</div> }
        @if (TempData["ReviewError"] is string error) { <div class="review-notice review-error" role="alert">@error</div> }
        @if (!ViewData.ModelState.IsValid) { <div class="review-notice review-error" role="alert"><strong>Please check your submission.</strong>@Html.ValidationSummary(false)</div> }
        @RenderBody()
        <footer class="review-footer">FMS MARKETPLACE <span>Good work deserves a good word.</span></footer>
    </main>
</body>
</html>

```
### FMS/Views/Shared/_ReviewList.cshtml
```cshtml
@model FMS.Models.ReviewPage
<section class="review-section" aria-labelledby="reviews-title">
    <h2 id="reviews-title">Ratings &amp; reviews</h2>
    @if (Model.Average.HasValue)
    {
        <div class="review-summary">
            <div><strong>@Model.Average.Value.ToString("0.0")<span aria-hidden="true"> / 5</span></strong><p>@Model.PublicCount public review@(Model.PublicCount == 1 ? "" : "s")</p><small>Overall rating, before filters</small></div>
            <div class="review-distribution">
                @for (var stars = 5; stars >= 1; stars--)
                {
                    var count = Model.Distribution.GetValueOrDefault(stars);
                    <div><span>@stars star@(stars == 1 ? "" : "s")</span><meter min="0" max="@Model.PublicCount" value="@count" aria-label="@stars stars: @count reviews">@count</meter><span>@count</span></div>
                }
            </div>
        </div>
    }
    else { <p class="review-empty-summary">No reviews yet. Public ratings appear once a visible review is available.</p> }
    <form class="review-filters" method="get" action="@Model.Path">
        @if (Model.AdminActions)
        {
            <div><label for="review-search">Search reviews</label><input id="review-search" type="search" name="Search" value="@Model.Filter.Search" maxlength="200" placeholder="Title, feedback, customer or service" /></div>
            <div><label for="review-visibility">Visibility</label><select id="review-visibility" name="Visibility"><option value="all" selected="@(Model.Filter.Visibility == "all")">All reviews</option><option value="visible" selected="@(Model.Filter.Visibility == "visible")">Visible</option><option value="hidden" selected="@(Model.Filter.Visibility == "hidden")">Hidden</option></select></div>
        }
        <div><label for="review-rating">Rating</label><select id="review-rating" name="Rating"><option value="">All ratings</option>
            @for (var stars = 5; stars >= 1; stars--) { <option value="@stars" selected="@(Model.Filter.Rating == stars)">@stars star@(stars == 1 ? "" : "s")</option> }
        </select></div>
        <div><label for="review-sort">Sort by</label><select id="review-sort" name="Sort"><option value="newest" selected="@(Model.Filter.Sort == "newest")">Newest first</option><option value="highest" selected="@(Model.Filter.Sort == "highest")">Highest rating</option></select></div>
        <button type="submit" class="jobs-button jobs-button-small">Apply filters</button><a class="jobs-text-link" href="@Model.Path">Clear</a>
    </form>
    <p class="review-result-count">@Model.Total matching review@(Model.Total == 1 ? "" : "s")</p>
    @foreach (var review in Model.Reviews)
    {
        <article class="review-card">
            <div class="review-card-top"><strong>@review.CustomerProfile.User.FullName</strong><span class="review-stars" aria-label="@review.Rating out of 5 stars"><span aria-hidden="true">@(new string('\u2605', review.Rating))@(new string('\u2606', 5 - review.Rating))</span></span></div>
            <p class="review-date"><time datetime="@review.ReviewDate.ToString("yyyy-MM-ddTHH:mm:ss'Z'")">@review.ReviewDate.ToString("dd MMM yyyy") UTC</time>@if (review.UpdatedAtUtc.HasValue) { <span> &middot; Edited @review.UpdatedAtUtc.Value.ToString("dd MMM yyyy") UTC</span> }</p>
            <h3>@review.Title</h3><p class="review-content">@(review.Comment ?? "No written feedback was supplied.")</p>
            <a class="jobs-text-link" href="/Services/Details/@review.OrderItem.ServiceId">@review.OrderItem.Service.ServiceTitle</a>
            @if (review.IsHidden) { <p class="review-hidden">Hidden by moderation. This review does not affect public ratings.</p> }
            @if (Model.CustomerActions) { <div class="review-actions"><a class="jobs-text-link" href="/Reviews/Edit/@review.ReviewId">Edit review</a><a class="review-danger-link" href="/Reviews/Delete/@review.ReviewId">Delete review</a></div> }
            @if (Model.AdminActions) { <div class="review-actions"><a class="jobs-text-link" href="/Reviews/Moderate/@review.ReviewId">@(review.IsHidden ? "Restore / view history" : "Moderate / view history") &#8599;</a></div> }
        </article>
    }
    @if (Model.Reviews.Count == 0) { <div class="jobs-empty"><h3>No matching reviews.</h3><p>Try another rating or clear the filters.</p></div> }
    <nav class="review-pagination" aria-label="Review pages">
        @if (Model.Filter.Page > 1) { <a href="@Model.PageUrl(Model.Filter.Page - 1)" rel="prev">&#8592; Previous</a> }
        <span>Page @Model.Filter.Page of @Model.Pages</span>
        @if (Model.Filter.Page < Model.Pages) { <a href="@Model.PageUrl(Model.Filter.Page + 1)" rel="next">Next &#8594;</a> }
    </nav>
</section>

```
### FMS/Views/Reviews/Index.cshtml
```cshtml
@model FMS.Models.ReviewPage
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = Model.AdminActions ? "Review moderation" : "My reviews"; }
<p class="eyebrow">FEEDBACK THAT MOVES US FORWARD</p>
<div class="jobs-heading"><div><h1>@ViewData["Title"]</h1><p>@(Model.AdminActions ? "Manage visibility with a reason and a recorded moderation history. Customer feedback is never rewritten." : Model.CustomerActions ? "Share your experience and manage reviews of completed purchases." : "Read customer feedback on your services. Ratings and comments belong to the customer.")</p></div>
    @if (Model.CustomerActions) { <a class="jobs-button" href="/Reviews/Eligible">Review a completed order <span aria-hidden="true">&#8599;</span></a> }
</div>
@await Html.PartialAsync("~/Views/Shared/_ReviewList.cshtml", Model)

```
### FMS/Views/Reviews/Eligible.cshtml
```cshtml
@model FMS.Models.EligibleReviewPage
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = "Review a completed order"; }
<a class="jobs-back-link" href="/Reviews">&#8592; My reviews</a><h1>How did it go?</h1>
<p class="jobs-lead">Choose a service from a completed purchase. Each order can have one active review, even when it contains several services.</p>
@foreach (var order in Model.Orders)
{
    <section class="review-card"><h2>Order #@order.OrderId</h2><p class="review-date">Purchased @order.OrderDate.ToString("dd MMM yyyy") UTC &middot; Completed</p>
        @foreach (var item in order.OrderItems.Where(item => item.Service.FreelancerId != Model.CustomerId))
        { <div class="review-order-item"><span>@item.Service.ServiceTitle</span><a class="jobs-button jobs-button-small" href="/Reviews/Create?orderItemId=@item.OrderItemId">Review this service</a></div> }
    </section>
}
@if (Model.Orders.Count == 0) { <section class="jobs-empty"><h2>No orders ready for review.</h2><p>Completed orders you purchased from another freelancer appear here once they are eligible. Orders with an existing review are listed under My reviews.</p></section> }
<nav class="review-pagination" aria-label="Completed order pages">@if (Model.Page > 1) { <a href="/Reviews/Eligible?page=@(Model.Page - 1)">Previous</a> }<span>Page @Model.Page of @Model.Pages</span>@if (Model.Page < Model.Pages) { <a href="/Reviews/Eligible?page=@(Model.Page + 1)">Next</a> }</nav>

```
### FMS/Views/Reviews/Form.cshtml
```cshtml
@model FMS.Models.ReviewFormPage
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = Model.Id.HasValue ? "Edit review" : "Write a review"; }
<a class="jobs-back-link" href="/Reviews">&#8592; My reviews</a><p class="eyebrow">YOUR EXPERIENCE, IN YOUR WORDS</p><h1>@ViewData["Title"]</h1>
<p class="jobs-lead">@Model.Item.Service.ServiceTitle &middot; Order #@Model.Item.OrderId</p>
<form class="jobs-form review-form" method="post" action="@(Model.Id.HasValue ? $"/Reviews/Edit/{Model.Id}" : $"/Reviews/Create?orderItemId={Model.Item.OrderItemId}")">
    @Html.AntiForgeryToken()
    @if (Model.Id.HasValue) { <input type="hidden" name="RowVersion" value="@Model.Form.RowVersion" /> }
    <fieldset class="review-rating-input"><legend>Your rating (required)</legend><p id="rating-help">Use Tab to enter the star group, then arrow keys to choose a rating.</p>
        <div class="review-star-options">
            @for (var star = 1; star <= 5; star++) { <label><input type="radio" name="Rating" value="@star" checked="@(Model.Form.Rating == star)" required aria-describedby="rating-help rating-error" /><span><span aria-hidden="true">&#9733;</span> @star star@(star == 1 ? "" : "s")</span></label> }
        </div>
        @Html.ValidationMessage("Rating", null, new { id = "rating-error", @class = "review-field-error" })
    </fieldset>
    <label for="Title">Review title (required)</label><input id="Title" name="Title" value="@Model.Form.Title" minlength="3" maxlength="120" required aria-describedby="title-error" placeholder="A short summary of your experience" />
    @Html.ValidationMessage("Title", null, new { id = "title-error", @class = "review-field-error" })
    <label for="Comment">Your feedback (required)</label><textarea id="Comment" name="Comment" rows="7" minlength="10" maxlength="2000" required aria-describedby="comment-help comment-error">@Model.Form.Comment</textarea>
    <small id="comment-help">Use 10 to 2,000 characters. Describe the work and collaboration. Do not include private information.</small>
    @Html.ValidationMessage("Comment", null, new { id = "comment-error", @class = "review-field-error" })
    <div class="jobs-form-actions"><button type="submit" class="jobs-button">@(Model.Id.HasValue ? "Save changes" : "Publish review") <span aria-hidden="true">&#8599;</span></button><a class="jobs-text-link" href="/Reviews">Cancel</a></div>
</form>

```
### FMS/Views/Reviews/Delete.cshtml
```cshtml
@model FMS.Models.Review
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = "Delete review"; }
<a class="jobs-back-link" href="/Reviews">&#8592; My reviews</a><h1>Delete this review?</h1>
<p class="jobs-lead">It will be removed from public listings and rating calculations. Internal moderation records are retained.</p>
<article class="review-card"><h2>@Model.Title</h2><p>@Model.Rating out of 5 stars</p><p class="review-content">@Model.Comment</p></article>
<form method="post" action="/Reviews/Delete/@Model.ReviewId">@Html.AntiForgeryToken()<input type="hidden" name="rowVersion" value="@Convert.ToBase64String(Model.RowVersion)" />
    <div class="jobs-form-actions"><button type="submit" class="jobs-danger-button">Yes, delete my review</button><a class="jobs-text-link" href="/Reviews">Keep review</a></div>
</form>

```
### FMS/Views/Reviews/Moderate.cshtml
```cshtml
@model FMS.Models.ReviewModerationPage
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = "Moderate review"; }
<a class="jobs-back-link" href="/Reviews/Moderation">&#8592; Review moderation</a><h1>@(Model.Review.IsHidden ? "Restore a review" : "Hide a review")</h1>
<article class="review-card"><p>@Model.Review.CustomerProfile.User.FullName &middot; @Model.Review.Rating out of 5 stars &middot; @Model.Review.ReviewDate.ToString("dd MMM yyyy") UTC</p><h2>@Model.Review.Title</h2><p class="review-content">@Model.Review.Comment</p><p class="review-date">@Model.Review.OrderItem.Service.ServiceTitle &middot; @(Model.Review.IsHidden ? "Hidden" : "Visible")</p></article>
<form class="jobs-form review-form" method="post" action="/Reviews/Moderate/@Model.Review.ReviewId">
    @Html.AntiForgeryToken()<input type="hidden" name="RowVersion" value="@Model.Form.RowVersion" /><input type="hidden" name="Hide" value="@Model.Form.Hide.ToString().ToLowerInvariant()" />
    <label for="Reason">Moderation reason (required)</label><textarea id="Reason" name="Reason" rows="4" minlength="5" maxlength="500" required aria-describedby="reason-help reason-error">@Model.Form.Reason</textarea>
    <small id="reason-help">This decision records your identity, the time, and this reason. Customer feedback stays unchanged.</small>
    @Html.ValidationMessage("Reason", null, new { id = "reason-error", @class = "review-field-error" })
    <div class="jobs-form-actions"><button type="submit" class="jobs-button">@(Model.Form.Hide ? "Hide review" : "Restore review")</button><a class="jobs-text-link" href="/Reviews/Moderation">Cancel</a></div>
</form>
<section class="review-history"><h2>Moderation history</h2>
    @foreach (var entry in Model.Review.Moderations.OrderByDescending(entry => entry.ModeratedAtUtc).ThenByDescending(entry => entry.ReviewModerationId))
    { <article class="review-card"><strong>@(entry.Hidden ? "Hidden" : "Restored") by @entry.Admin.FullName</strong><p class="review-date">@entry.ModeratedAtUtc.ToString("dd MMM yyyy, HH:mm") UTC</p><p class="review-content">@entry.Reason</p></article> }
    @if (Model.Review.Moderations.Count == 0) { <p class="jobs-lead">No moderation actions have been recorded.</p> }
</section>

```
### FMS/Views/Reviews/Error.cshtml
```cshtml
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = "Reviews unavailable"; }
<section class="jobs-empty"><h1>Let's try that again.</h1><p>@ViewData["ReviewError"]</p><a class="jobs-button" href="/Reviews">Back to reviews</a> <a class="jobs-text-link" href="/Services">Browse services</a></section>

```
### FMS/Views/Freelancers/Details.cshtml
```cshtml
@model FMS.Models.FreelancerDetailsPage
@{ Layout = "~/Views/Shared/_ReviewLayout.cshtml"; ViewData["Title"] = Model.Profile.User.FullName; }
<a class="jobs-back-link" href="/Services">&#8592; Browse services</a><p class="eyebrow">MEET THE FREELANCER</p>
<section class="review-card"><h1>@Model.Profile.User.FullName</h1><p class="review-content">@(Model.Profile.Description ?? "Explore this freelancer's services and customer feedback.")</p><p class="review-date">@(Model.Profile.Availability ? "Available for work" : "Not currently available")</p></section>
<section class="review-section"><h2>Services</h2><div class="service-grid">@foreach (var service in Model.Services) { <article class="service-card"><h3><a href="/Services/Details/@service.ServiceId">@service.ServiceTitle</a></h3><p>@service.Price.ToString("C") &middot; @service.DeliveryDays days</p></article> }</div>@if (Model.Services.Count == 0) { <p class="jobs-lead">No published services yet.</p> }</section>
@await Html.PartialAsync("~/Views/Shared/_ReviewList.cshtml", Model.Reviews)

```
### FMS/wwwroot/css/reviews.css
```css
.review-main { width: min(100% - 48px, 1040px); padding-top: 45px; }
.review-nav { display: flex; gap: 22px; margin-left: auto; margin-right: 25px; font-size: 11px; color: var(--green); font-weight: 600; }
.review-page :focus-visible { outline: 2px solid var(--green); outline-offset: 4px; }
.review-skip { position: absolute; top: -100px; left: 15px; padding: 12px; background: var(--green); color: white; z-index: 10; }.review-skip:focus { top: 10px; }
.review-notice { padding: 15px 18px; margin-bottom: 22px; border-left: 3px solid #739a68; background: #edf4e8; color: #35553c; font-size: 12px; line-height: 1.7; }
.review-error { border-color: var(--coral); background: #fff1eb; color: #803e2c; }.review-error ul { margin: 6px 0 0; padding-left: 20px; }
.review-section { margin-top: 34px; }.review-section > h2, .review-history > h2 { font-size: 23px; font-weight: 600; }
.review-summary { display: grid; grid-template-columns: 1fr 2fr; gap: 30px; padding: 25px; border: 1px solid var(--line); background: white; }
.review-summary strong { color: var(--green); font: 600 40px var(--display); }.review-summary strong span { font-size: 18px; color: var(--muted); }
.review-summary p { margin: 8px 0; font-size: 12px; }.review-summary small { font-size: 10px; color: var(--muted); }
.review-distribution { display: grid; gap: 8px; }.review-distribution > div { display: grid; grid-template-columns: 50px 1fr 30px; gap: 10px; align-items: center; font-size: 10px; color: var(--muted); }
.review-distribution meter { width: 100%; height: 16px; accent-color: var(--green); }.review-distribution meter::-webkit-meter-optimum-value { background: var(--green); }
.review-empty-summary { padding: 23px; border: 1px solid var(--line); background: #edf2e8; font-size: 12px; line-height: 1.8; color: var(--green); }
.review-filters { display: flex; flex-wrap: wrap; align-items: end; gap: 12px; margin: 22px 0; }.review-filters > div { display: grid; gap: 7px; }.review-filters label { font-size: 10px; font-weight: 600; }
.review-filters input, .review-filters select { min-height: 38px; max-width: 100%; padding: 9px; background: white; border: 1px solid var(--line); color: var(--ink); font: 11px var(--body); }.review-filters > a { padding: 11px 0; }
.review-result-count, .review-date { color: var(--muted); font-size: 10px; line-height: 1.8; }.review-card { margin-top: 15px; padding: 25px; border: 1px solid var(--line); background: white; overflow-wrap: anywhere; }
.review-card h2 { font-size: 19px; }.review-card h3 { margin: 17px 0 10px; font: 600 16px var(--display); }.review-card-top { display: flex; flex-wrap: wrap; justify-content: space-between; gap: 12px; font-size: 12px; }
.review-stars { color: #99672c; font-size: 17px; letter-spacing: 2px; }.review-content { color: #536057; font-size: 12px; line-height: 1.9; white-space: pre-wrap; overflow-wrap: anywhere; }
.review-hidden { padding: 10px; margin: 15px 0 0; background: #fff3dc; color: #855b1a; font-size: 11px; line-height: 1.7; }.review-actions { display: flex; gap: 20px; padding-top: 18px; }.review-danger-link { color: #a34a34; font-size: 11px; font-weight: 600; }
.review-pagination { display: flex; align-items: center; justify-content: center; gap: 25px; margin: 25px 0; font-size: 11px; color: var(--green); }.review-pagination a { font-weight: 700; }
.review-form { max-width: 760px; gap: 12px; }.review-form small { color: var(--muted); font-size: 10px; line-height: 1.8; }.review-field-error { color: #a34a34; font-size: 11px; }.review-field-error:empty { display: none; }
.review-rating-input { margin: 0 0 10px; padding: 0; border: 0; }.review-rating-input legend { margin-bottom: 7px; font-size: 12px; font-weight: 600; }.review-rating-input > p { font-size: 10px; color: var(--muted); }
.review-star-options { display: flex; flex-wrap: wrap; gap: 8px; }.review-star-options label { cursor: pointer; }.review-star-options input { position: absolute; width: 1px; height: 1px; min-height: 0; opacity: 0; }
.review-star-options label > span { display: inline-block; padding: 11px; border: 1px solid var(--line); color: #617064; font-size: 11px; }.review-star-options input:checked + span { border-color: var(--green); background: var(--green); color: white; }.review-star-options input:focus-visible + span { outline: 2px solid var(--coral); outline-offset: 3px; }
.review-star-options span > span { color: #a87c40; }.review-star-options input:checked + span > span { color: var(--lime); }.review-order-item { display: flex; align-items: center; justify-content: space-between; gap: 20px; padding: 14px 0; border-top: 1px solid var(--line); font-size: 12px; }.review-order-item > span { overflow-wrap: anywhere; }
.review-history { margin-top: 35px; }.review-history .review-card > strong { font-size: 12px; }.review-footer { display: flex; justify-content: space-between; gap: 15px; margin-top: 45px; padding-top: 20px; border-top: 1px solid var(--line); font-size: 9px; color: var(--muted); }
@media (max-width: 640px) { .review-main { width: calc(100% - 32px); padding-top: 30px; }.review-page .workspace-header { padding: 15px 18px; flex-wrap: wrap; gap: 18px; }.review-nav { order: 3; width: 100%; margin: 0; gap: 18px; }.review-page .workspace-header > form { margin-left: auto; }.review-summary { grid-template-columns: 1fr; gap: 18px; padding: 20px; }.review-card { padding: 20px; }.review-filters { gap: 14px; }.review-filters > div { flex: 1; min-width: 120px; }.review-order-item { align-items: flex-start; flex-direction: column; gap: 12px; }.review-footer { flex-direction: column; }.review-form { padding: 20px; } }

```
### FMS/Models/Migrations/20261116141339_ReviewAndRatingSystem.cs
```csharp
using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FMS.Models.Migrations
{
    /// <inheritdoc />
    public partial class ReviewAndRatingSystem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT item.OrderId FROM Reviews AS review
                    INNER JOIN OrderItems AS item ON item.OrderItemId = review.OrderItemId
                    GROUP BY item.OrderId HAVING COUNT(*) > 1)
                    THROW 50001, 'Some existing orders have multiple item reviews. No reviews were removed. Reconcile those duplicates before applying ReviewAndRatingSystem.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews");

            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAtUtc",
                table: "Reviews",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsHidden",
                table: "Reviews",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "OrderId",
                table: "Reviews",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Reviews",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<string>(
                name: "Title",
                table: "Reviews",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "Customer review");

            migrationBuilder.AddColumn<DateTime>(
                name: "UpdatedAtUtc",
                table: "Reviews",
                type: "datetime2",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE review SET OrderId = item.OrderId
                FROM Reviews AS review INNER JOIN OrderItems AS item ON item.OrderItemId = review.OrderItemId;
                """);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_OrderItems_OrderItemId_OrderId",
                table: "OrderItems",
                columns: new[] { "OrderItemId", "OrderId" });

            migrationBuilder.CreateTable(
                name: "ReviewModerations",
                columns: table => new
                {
                    ReviewModerationId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReviewId = table.Column<int>(type: "int", nullable: false),
                    AdminId = table.Column<int>(type: "int", nullable: false),
                    Hidden = table.Column<bool>(type: "bit", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ModeratedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReviewModerations", x => x.ReviewModerationId);
                    table.ForeignKey(
                        name: "FK_ReviewModerations_Reviews_ReviewId",
                        column: x => x.ReviewId,
                        principalTable: "Reviews",
                        principalColumn: "ReviewId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReviewModerations_Users_AdminId",
                        column: x => x.AdminId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderId",
                table: "Reviews",
                column: "OrderId",
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                unique: true,
                filter: "[DeletedAtUtc] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewModerations_AdminId",
                table: "ReviewModerations",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_ReviewModerations_ReviewId",
                table: "ReviewModerations",
                column: "ReviewId");

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews",
                columns: new[] { "OrderItemId", "OrderId" },
                principalTable: "OrderItems",
                principalColumns: new[] { "OrderItemId", "OrderId" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_Orders_OrderId",
                table: "Reviews",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT OrderItemId FROM Reviews GROUP BY OrderItemId HAVING COUNT(*) > 1)
                    THROW 50002, 'Rollback would conflict with historical deleted reviews. No reviews were removed. Review the retained records before rolling back.', 1;
                """);
            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId_OrderId",
                table: "Reviews");

            migrationBuilder.DropForeignKey(
                name: "FK_Reviews_Orders_OrderId",
                table: "Reviews");

            migrationBuilder.DropTable(
                name: "ReviewModerations");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews");

            migrationBuilder.DropIndex(
                name: "IX_Reviews_OrderItemId_OrderId",
                table: "Reviews");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_OrderItems_OrderItemId_OrderId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DeletedAtUtc",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "IsHidden",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "OrderId",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "Title",
                table: "Reviews");

            migrationBuilder.DropColumn(
                name: "UpdatedAtUtc",
                table: "Reviews");

            migrationBuilder.CreateIndex(
                name: "IX_Reviews_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Reviews_OrderItems_OrderItemId",
                table: "Reviews",
                column: "OrderItemId",
                principalTable: "OrderItems",
                principalColumn: "OrderItemId",
                onDelete: ReferentialAction.Cascade);
        }
    }
}

```
### FMS/Models/Migrations/20261116141339_ReviewAndRatingSystem.Designer.cs
```csharp
// <auto-generated />
using System;
using FMS.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

#nullable disable

namespace FMS.Models.Migrations
{
    [DbContext(typeof(DB))]
    [Migration("20261116141339_ReviewAndRatingSystem")]
    partial class ReviewAndRatingSystem
    {
        /// <inheritdoc />
        protected override void BuildTargetModel(ModelBuilder modelBuilder)
        {
#pragma warning disable 612, 618
            modelBuilder
                .HasAnnotation("ProductVersion", "10.0.14")
                .HasAnnotation("Relational:MaxIdentifierLength", 128);

            SqlServerModelBuilderExtensions.UseIdentityColumns(modelBuilder);

            modelBuilder.Entity("FMS.Models.Category", b =>
                {
                    b.Property<int>("CategoryId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("CategoryId"));

                    b.Property<string>("CategoryName")
                        .IsRequired()
                        .HasMaxLength(120)
                        .HasColumnType("nvarchar(120)");

                    b.Property<string>("Description")
                        .HasMaxLength(1000)
                        .HasColumnType("nvarchar(1000)");

                    b.HasKey("CategoryId");

                    b.HasIndex("CategoryName")
                        .IsUnique();

                    b.ToTable("Categories");
                });

            modelBuilder.Entity("FMS.Models.CustomerEnquiry", b =>
                {
                    b.Property<int>("CustomerEnquiryId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("CustomerEnquiryId"));

                    b.Property<int>("Category")
                        .HasColumnType("int");

                    b.Property<DateTime>("CreatedAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<int>("CustomerId")
                        .HasColumnType("int");

                    b.Property<string>("Description")
                        .IsRequired()
                        .HasMaxLength(5000)
                        .HasColumnType("nvarchar(max)");

                    b.Property<int>("Priority")
                        .HasColumnType("int");

                    b.Property<byte[]>("RowVersion")
                        .IsConcurrencyToken()
                        .IsRequired()
                        .ValueGeneratedOnAddOrUpdate()
                        .HasColumnType("rowversion");

                    b.Property<int>("Status")
                        .HasColumnType("int");

                    b.Property<string>("Subject")
                        .IsRequired()
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.Property<DateTime>("UpdatedAtUtc")
                        .HasColumnType("datetime2");

                    b.HasKey("CustomerEnquiryId");

                    b.HasIndex("CustomerId", "UpdatedAtUtc");

                    b.HasIndex("Status", "UpdatedAtUtc");

                    b.ToTable("CustomerEnquiries", t =>
                        {
                            t.HasCheckConstraint("CK_CustomerEnquiries_Category", "[Category] IN (1, 2, 3, 4, 5)");

                            t.HasCheckConstraint("CK_CustomerEnquiries_Priority", "[Priority] IN (1, 2, 3)");

                            t.HasCheckConstraint("CK_CustomerEnquiries_Status", "[Status] IN (1, 2, 3, 4)");
                        });
                });

            modelBuilder.Entity("FMS.Models.CustomerProfile", b =>
                {
                    b.Property<int>("CustomerId")
                        .HasColumnType("int");

                    b.Property<string>("BillingAddress")
                        .HasMaxLength(1000)
                        .HasColumnType("nvarchar(1000)");

                    b.Property<string>("CompanyName")
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.Property<string>("Country")
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.HasKey("CustomerId");

                    b.ToTable("CustomerProfiles");
                });

            modelBuilder.Entity("FMS.Models.EnquiryReply", b =>
                {
                    b.Property<int>("EnquiryReplyId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("EnquiryReplyId"));

                    b.Property<int>("AuthorId")
                        .HasColumnType("int");

                    b.Property<string>("Content")
                        .IsRequired()
                        .HasMaxLength(5000)
                        .HasColumnType("nvarchar(max)");

                    b.Property<DateTime>("CreatedAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<int>("CustomerEnquiryId")
                        .HasColumnType("int");

                    b.Property<bool>("IsStaffReply")
                        .HasColumnType("bit");

                    b.HasKey("EnquiryReplyId");

                    b.HasIndex("AuthorId");

                    b.HasIndex("CustomerEnquiryId");

                    b.ToTable("EnquiryReplies");
                });

            modelBuilder.Entity("FMS.Models.FreelancerProfile", b =>
                {
                    b.Property<int>("FreelancerId")
                        .HasColumnType("int");

                    b.Property<bool>("Availability")
                        .HasColumnType("bit");

                    b.Property<string>("Description")
                        .HasMaxLength(4000)
                        .HasColumnType("nvarchar(4000)");

                    b.Property<string>("Experience")
                        .HasMaxLength(2000)
                        .HasColumnType("nvarchar(2000)");

                    b.Property<decimal?>("HourlyRate")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.Property<string>("PortfolioUrl")
                        .HasMaxLength(2048)
                        .HasColumnType("nvarchar(2048)");

                    b.Property<decimal>("Rating")
                        .ValueGeneratedOnAdd()
                        .HasPrecision(3, 2)
                        .HasColumnType("decimal(3,2)")
                        .HasDefaultValue(0m);

                    b.HasKey("FreelancerId");

                    b.ToTable("FreelancerProfiles", t =>
                        {
                            t.HasCheckConstraint("CK_FreelancerProfiles_Rating", "[Rating] >= 0 AND [Rating] <= 5");
                        });
                });

            modelBuilder.Entity("FMS.Models.FreelancerSkill", b =>
                {
                    b.Property<int>("FreelancerId")
                        .HasColumnType("int");

                    b.Property<int>("SkillId")
                        .HasColumnType("int");

                    b.HasKey("FreelancerId", "SkillId");

                    b.HasIndex("SkillId");

                    b.ToTable("FreelancerSkills");
                });

            modelBuilder.Entity("FMS.Models.JobProposal", b =>
                {
                    b.Property<int>("JobProposalId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("JobProposalId"));

                    b.Property<decimal>("BidAmount")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.Property<string>("CoverLetter")
                        .IsRequired()
                        .HasMaxLength(4000)
                        .HasColumnType("nvarchar(4000)");

                    b.Property<int>("EstimatedDays")
                        .HasColumnType("int");

                    b.Property<int>("FreelancerId")
                        .HasColumnType("int");

                    b.Property<int>("JobRequestId")
                        .HasColumnType("int");

                    b.Property<DateTime>("SubmittedAtUtc")
                        .HasColumnType("datetime2");

                    b.HasKey("JobProposalId");

                    b.HasIndex("FreelancerId");

                    b.HasIndex("JobRequestId", "FreelancerId")
                        .IsUnique();

                    b.ToTable("JobProposals", t =>
                        {
                            t.HasCheckConstraint("CK_JobProposals_BidAmount", "[BidAmount] > 0");

                            t.HasCheckConstraint("CK_JobProposals_EstimatedDays", "[EstimatedDays] > 0");
                        });
                });

            modelBuilder.Entity("FMS.Models.JobRequest", b =>
                {
                    b.Property<int>("JobRequestId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("JobRequestId"));

                    b.Property<decimal?>("Budget")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.Property<DateTime>("CreatedAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<int>("CustomerId")
                        .HasColumnType("int");

                    b.Property<DateTime?>("DeadlineUtc")
                        .HasColumnType("datetime2");

                    b.Property<string>("Description")
                        .IsRequired()
                        .HasMaxLength(4000)
                        .HasColumnType("nvarchar(4000)");

                    b.Property<DateTime?>("HiredAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<int?>("HiredFreelancerId")
                        .HasColumnType("int");

                    b.Property<int>("Status")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasDefaultValue(1);

                    b.Property<string>("Title")
                        .IsRequired()
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.HasKey("JobRequestId");

                    b.HasIndex("CustomerId");

                    b.HasIndex("HiredFreelancerId");

                    b.ToTable("JobRequests", t =>
                        {
                            t.HasCheckConstraint("CK_JobRequests_Budget", "[Budget] IS NULL OR [Budget] >= 0");
                        });
                });

            modelBuilder.Entity("FMS.Models.Message", b =>
                {
                    b.Property<int>("MessageId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("MessageId"));

                    b.Property<bool>("IsRead")
                        .HasColumnType("bit");

                    b.Property<string>("MessageContent")
                        .IsRequired()
                        .HasMaxLength(8000)
                        .HasColumnType("nvarchar(max)");

                    b.Property<int>("ReceiverId")
                        .HasColumnType("int");

                    b.Property<int>("SenderId")
                        .HasColumnType("int");

                    b.Property<DateTime>("SentDate")
                        .HasColumnType("datetime2");

                    b.HasKey("MessageId");

                    b.HasIndex("ReceiverId");

                    b.HasIndex("SenderId");

                    b.ToTable("Messages");
                });

            modelBuilder.Entity("FMS.Models.Notification", b =>
                {
                    b.Property<int>("NotificationId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("NotificationId"));

                    b.Property<string>("Content")
                        .IsRequired()
                        .HasMaxLength(2000)
                        .HasColumnType("nvarchar(2000)");

                    b.Property<DateTime>("CreatedDate")
                        .HasColumnType("datetime2");

                    b.Property<bool>("IsRead")
                        .HasColumnType("bit");

                    b.Property<int>("NotificationType")
                        .HasColumnType("int");

                    b.Property<int>("UserId")
                        .HasColumnType("int");

                    b.HasKey("NotificationId");

                    b.HasIndex("UserId");

                    b.ToTable("Notifications");
                });

            modelBuilder.Entity("FMS.Models.Order", b =>
                {
                    b.Property<int>("OrderId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("OrderId"));

                    b.Property<int>("CustomerId")
                        .HasColumnType("int");

                    b.Property<DateTime>("OrderDate")
                        .HasColumnType("datetime2");

                    b.Property<int>("OrderStatus")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasDefaultValue(1);

                    b.Property<decimal>("TotalAmount")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.HasKey("OrderId");

                    b.HasIndex("CustomerId");

                    b.ToTable("Orders", t =>
                        {
                            t.HasCheckConstraint("CK_Orders_TotalAmount", "[TotalAmount] >= 0");
                        });
                });

            modelBuilder.Entity("FMS.Models.OrderItem", b =>
                {
                    b.Property<int>("OrderItemId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("OrderItemId"));

                    b.Property<DateTime?>("DeliveryDate")
                        .HasColumnType("datetime2");

                    b.Property<int>("OrderId")
                        .HasColumnType("int");

                    b.Property<int>("Quantity")
                        .HasColumnType("int");

                    b.Property<string>("Requirements")
                        .HasMaxLength(4000)
                        .HasColumnType("nvarchar(4000)");

                    b.Property<int>("ServiceId")
                        .HasColumnType("int");

                    b.Property<decimal>("UnitPrice")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.HasKey("OrderItemId");

                    b.HasIndex("OrderId");

                    b.HasIndex("ServiceId");

                    b.ToTable("OrderItems", t =>
                        {
                            t.HasCheckConstraint("CK_OrderItems_Quantity", "[Quantity] > 0");

                            t.HasCheckConstraint("CK_OrderItems_UnitPrice", "[UnitPrice] >= 0");
                        });
                });

            modelBuilder.Entity("FMS.Models.Payment", b =>
                {
                    b.Property<int>("PaymentId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("PaymentId"));

                    b.Property<decimal>("Amount")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.Property<int>("OrderId")
                        .HasColumnType("int");

                    b.Property<DateTime>("PaymentDate")
                        .HasColumnType("datetime2");

                    b.Property<int>("PaymentMethod")
                        .HasColumnType("int");

                    b.Property<int>("PaymentStatus")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasDefaultValue(1);

                    b.Property<string>("TransactionReference")
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.HasKey("PaymentId");

                    b.HasIndex("OrderId");

                    b.HasIndex("TransactionReference")
                        .IsUnique()
                        .HasFilter("[TransactionReference] IS NOT NULL");

                    b.ToTable("Payments", t =>
                        {
                            t.HasCheckConstraint("CK_Payments_Amount", "[Amount] >= 0");
                        });
                });

            modelBuilder.Entity("FMS.Models.Portfolio", b =>
                {
                    b.Property<int>("PortfolioId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("PortfolioId"));

                    b.Property<DateTime>("CreatedDate")
                        .HasColumnType("datetime2");

                    b.Property<string>("Description")
                        .HasMaxLength(3000)
                        .HasColumnType("nvarchar(3000)");

                    b.Property<int>("FreelancerId")
                        .HasColumnType("int");

                    b.Property<string>("ImageUrl")
                        .HasMaxLength(2048)
                        .HasColumnType("nvarchar(2048)");

                    b.Property<string>("ProjectTitle")
                        .IsRequired()
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.Property<string>("ProjectUrl")
                        .HasMaxLength(2048)
                        .HasColumnType("nvarchar(2048)");

                    b.HasKey("PortfolioId");

                    b.HasIndex("FreelancerId");

                    b.ToTable("Portfolios");
                });

            modelBuilder.Entity("FMS.Models.ProjectMilestone", b =>
                {
                    b.Property<int>("ProjectMilestoneId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("ProjectMilestoneId"));

                    b.Property<DateTime>("CreatedAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<string>("Description")
                        .HasMaxLength(2000)
                        .HasColumnType("nvarchar(2000)");

                    b.Property<DateTime?>("DueDateUtc")
                        .HasColumnType("datetime2");

                    b.Property<int>("JobRequestId")
                        .HasColumnType("int");

                    b.Property<string>("ProgressUpdate")
                        .HasMaxLength(2000)
                        .HasColumnType("nvarchar(2000)");

                    b.Property<int>("Status")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasDefaultValue(1);

                    b.Property<string>("Title")
                        .IsRequired()
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.Property<DateTime>("UpdatedAtUtc")
                        .HasColumnType("datetime2");

                    b.HasKey("ProjectMilestoneId");

                    b.HasIndex("JobRequestId");

                    b.ToTable("ProjectMilestones", t =>
                        {
                            t.HasCheckConstraint("CK_ProjectMilestones_Status", "[Status] IN (1, 2, 3, 4)");
                        });
                });

            modelBuilder.Entity("FMS.Models.Review", b =>
                {
                    b.Property<int>("ReviewId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("ReviewId"));

                    b.Property<string>("Comment")
                        .HasMaxLength(2000)
                        .HasColumnType("nvarchar(2000)");

                    b.Property<int>("CustomerId")
                        .HasColumnType("int");

                    b.Property<DateTime?>("DeletedAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<bool>("IsHidden")
                        .HasColumnType("bit");

                    b.Property<int>("OrderId")
                        .HasColumnType("int");

                    b.Property<int>("OrderItemId")
                        .HasColumnType("int");

                    b.Property<int>("Rating")
                        .HasColumnType("int");

                    b.Property<DateTime>("ReviewDate")
                        .HasColumnType("datetime2");

                    b.Property<byte[]>("RowVersion")
                        .IsConcurrencyToken()
                        .IsRequired()
                        .ValueGeneratedOnAddOrUpdate()
                        .HasColumnType("rowversion");

                    b.Property<string>("Title")
                        .IsRequired()
                        .HasMaxLength(120)
                        .HasColumnType("nvarchar(120)");

                    b.Property<DateTime?>("UpdatedAtUtc")
                        .HasColumnType("datetime2");

                    b.HasKey("ReviewId");

                    b.HasIndex("CustomerId");

                    b.HasIndex("OrderId")
                        .IsUnique()
                        .HasFilter("[DeletedAtUtc] IS NULL");

                    b.HasIndex("OrderItemId")
                        .IsUnique()
                        .HasFilter("[DeletedAtUtc] IS NULL");

                    b.HasIndex("OrderItemId", "OrderId")
                        .IsUnique()
                        .HasFilter("[DeletedAtUtc] IS NULL");

                    b.ToTable("Reviews", t =>
                        {
                            t.HasCheckConstraint("CK_Reviews_Rating", "[Rating] >= 1 AND [Rating] <= 5");
                        });
                });

            modelBuilder.Entity("FMS.Models.ReviewModeration", b =>
                {
                    b.Property<int>("ReviewModerationId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("ReviewModerationId"));

                    b.Property<int>("AdminId")
                        .HasColumnType("int");

                    b.Property<bool>("Hidden")
                        .HasColumnType("bit");

                    b.Property<DateTime>("ModeratedAtUtc")
                        .HasColumnType("datetime2");

                    b.Property<string>("Reason")
                        .IsRequired()
                        .HasMaxLength(500)
                        .HasColumnType("nvarchar(500)");

                    b.Property<int>("ReviewId")
                        .HasColumnType("int");

                    b.HasKey("ReviewModerationId");

                    b.HasIndex("AdminId");

                    b.HasIndex("ReviewId");

                    b.ToTable("ReviewModerations");
                });

            modelBuilder.Entity("FMS.Models.Service", b =>
                {
                    b.Property<int>("ServiceId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("ServiceId"));

                    b.Property<int>("CategoryId")
                        .HasColumnType("int");

                    b.Property<int>("DeliveryDays")
                        .HasColumnType("int");

                    b.Property<string>("Description")
                        .IsRequired()
                        .HasMaxLength(5000)
                        .HasColumnType("nvarchar(max)");

                    b.Property<int>("FreelancerId")
                        .HasColumnType("int");

                    b.Property<decimal>("Price")
                        .HasPrecision(18, 2)
                        .HasColumnType("decimal(18,2)");

                    b.Property<int>("RevisionLimit")
                        .HasColumnType("int");

                    b.Property<int>("ServiceStatus")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasDefaultValue(1);

                    b.Property<string>("ServiceTitle")
                        .IsRequired()
                        .HasMaxLength(200)
                        .HasColumnType("nvarchar(200)");

                    b.HasKey("ServiceId");

                    b.HasIndex("CategoryId");

                    b.HasIndex("FreelancerId");

                    b.ToTable("Services", t =>
                        {
                            t.HasCheckConstraint("CK_Services_Price", "[Price] >= 0");
                        });
                });

            modelBuilder.Entity("FMS.Models.ServiceTag", b =>
                {
                    b.Property<int>("ServiceId")
                        .HasColumnType("int");

                    b.Property<int>("TagId")
                        .HasColumnType("int");

                    b.HasKey("ServiceId", "TagId");

                    b.HasIndex("TagId");

                    b.ToTable("ServiceTags");
                });

            modelBuilder.Entity("FMS.Models.Skill", b =>
                {
                    b.Property<int>("SkillId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("SkillId"));

                    b.Property<string>("Description")
                        .HasMaxLength(1000)
                        .HasColumnType("nvarchar(1000)");

                    b.Property<string>("SkillName")
                        .IsRequired()
                        .HasMaxLength(120)
                        .HasColumnType("nvarchar(120)");

                    b.HasKey("SkillId");

                    b.HasIndex("SkillName")
                        .IsUnique();

                    b.ToTable("Skills");
                });

            modelBuilder.Entity("FMS.Models.Tag", b =>
                {
                    b.Property<int>("TagId")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("TagId"));

                    b.Property<string>("TagName")
                        .IsRequired()
                        .HasMaxLength(80)
                        .HasColumnType("nvarchar(80)");

                    b.HasKey("TagId");

                    b.HasIndex("TagName")
                        .IsUnique();

                    b.ToTable("Tags");
                });

            modelBuilder.Entity("FMS.Models.User", b =>
                {
                    b.Property<int>("Id")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasColumnName("UserID");

                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("Id"));

                    b.Property<int>("AccountStatus")
                        .ValueGeneratedOnAdd()
                        .HasColumnType("int")
                        .HasDefaultValue(1);

                    b.Property<DateTime>("CreatedAtUtc")
                        .HasColumnType("datetime2")
                        .HasColumnName("RegistrationDate");

                    b.Property<string>("Email")
                        .IsRequired()
                        .HasMaxLength(254)
                        .HasColumnType("nvarchar(254)");

                    b.Property<string>("FullName")
                        .IsRequired()
                        .HasMaxLength(100)
                        .HasColumnType("nvarchar(100)");

                    b.Property<string>("NormalizedEmail")
                        .IsRequired()
                        .HasMaxLength(450)
                        .HasColumnType("nvarchar(450)");

                    b.Property<string>("PasswordHash")
                        .IsRequired()
                        .HasMaxLength(500)
                        .HasColumnType("nvarchar(500)")
                        .HasColumnName("Password");

                    b.Property<string>("PhoneNumber")
                        .HasMaxLength(32)
                        .HasColumnType("nvarchar(32)");

                    b.Property<string>("ProfilePicture")
                        .HasMaxLength(2048)
                        .HasColumnType("nvarchar(2048)");

                    b.Property<int>("Role")
                        .HasColumnType("int")
                        .HasColumnName("UserRole");

                    b.HasKey("Id");

                    b.HasIndex("NormalizedEmail")
                        .IsUnique();

                    b.ToTable("Users", t =>
                        {
                            t.HasCheckConstraint("CK_Users_Role", "[UserRole] IN (1, 2, 3)");
                        });
                });

            modelBuilder.Entity("FMS.Models.CustomerEnquiry", b =>
                {
                    b.HasOne("FMS.Models.User", "Customer")
                        .WithMany()
                        .HasForeignKey("CustomerId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("Customer");
                });

            modelBuilder.Entity("FMS.Models.CustomerProfile", b =>
                {
                    b.HasOne("FMS.Models.User", "User")
                        .WithOne("CustomerProfile")
                        .HasForeignKey("FMS.Models.CustomerProfile", "CustomerId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("User");
                });

            modelBuilder.Entity("FMS.Models.EnquiryReply", b =>
                {
                    b.HasOne("FMS.Models.User", "Author")
                        .WithMany()
                        .HasForeignKey("AuthorId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.CustomerEnquiry", "Enquiry")
                        .WithMany("Replies")
                        .HasForeignKey("CustomerEnquiryId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Author");

                    b.Navigation("Enquiry");
                });

            modelBuilder.Entity("FMS.Models.FreelancerProfile", b =>
                {
                    b.HasOne("FMS.Models.User", "User")
                        .WithOne("FreelancerProfile")
                        .HasForeignKey("FMS.Models.FreelancerProfile", "FreelancerId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("User");
                });

            modelBuilder.Entity("FMS.Models.FreelancerSkill", b =>
                {
                    b.HasOne("FMS.Models.FreelancerProfile", "FreelancerProfile")
                        .WithMany("FreelancerSkills")
                        .HasForeignKey("FreelancerId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.HasOne("FMS.Models.Skill", "Skill")
                        .WithMany("FreelancerSkills")
                        .HasForeignKey("SkillId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("FreelancerProfile");

                    b.Navigation("Skill");
                });

            modelBuilder.Entity("FMS.Models.JobProposal", b =>
                {
                    b.HasOne("FMS.Models.FreelancerProfile", "FreelancerProfile")
                        .WithMany("Proposals")
                        .HasForeignKey("FreelancerId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.JobRequest", "JobRequest")
                        .WithMany("Proposals")
                        .HasForeignKey("JobRequestId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("FreelancerProfile");

                    b.Navigation("JobRequest");
                });

            modelBuilder.Entity("FMS.Models.JobRequest", b =>
                {
                    b.HasOne("FMS.Models.CustomerProfile", "CustomerProfile")
                        .WithMany("JobRequests")
                        .HasForeignKey("CustomerId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.FreelancerProfile", null)
                        .WithMany()
                        .HasForeignKey("HiredFreelancerId")
                        .OnDelete(DeleteBehavior.Restrict);

                    b.Navigation("CustomerProfile");
                });

            modelBuilder.Entity("FMS.Models.Message", b =>
                {
                    b.HasOne("FMS.Models.User", "Receiver")
                        .WithMany("ReceivedMessages")
                        .HasForeignKey("ReceiverId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.User", "Sender")
                        .WithMany("SentMessages")
                        .HasForeignKey("SenderId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("Receiver");

                    b.Navigation("Sender");
                });

            modelBuilder.Entity("FMS.Models.Notification", b =>
                {
                    b.HasOne("FMS.Models.User", "User")
                        .WithMany("Notifications")
                        .HasForeignKey("UserId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("User");
                });

            modelBuilder.Entity("FMS.Models.Order", b =>
                {
                    b.HasOne("FMS.Models.CustomerProfile", "CustomerProfile")
                        .WithMany("Orders")
                        .HasForeignKey("CustomerId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("CustomerProfile");
                });

            modelBuilder.Entity("FMS.Models.OrderItem", b =>
                {
                    b.HasOne("FMS.Models.Order", "Order")
                        .WithMany("OrderItems")
                        .HasForeignKey("OrderId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.HasOne("FMS.Models.Service", "Service")
                        .WithMany("OrderItems")
                        .HasForeignKey("ServiceId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("Order");

                    b.Navigation("Service");
                });

            modelBuilder.Entity("FMS.Models.Payment", b =>
                {
                    b.HasOne("FMS.Models.Order", "Order")
                        .WithMany("Payments")
                        .HasForeignKey("OrderId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Order");
                });

            modelBuilder.Entity("FMS.Models.Portfolio", b =>
                {
                    b.HasOne("FMS.Models.FreelancerProfile", "FreelancerProfile")
                        .WithMany("PortfolioItems")
                        .HasForeignKey("FreelancerId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("FreelancerProfile");
                });

            modelBuilder.Entity("FMS.Models.ProjectMilestone", b =>
                {
                    b.HasOne("FMS.Models.JobRequest", "JobRequest")
                        .WithMany("Milestones")
                        .HasForeignKey("JobRequestId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("JobRequest");
                });

            modelBuilder.Entity("FMS.Models.Review", b =>
                {
                    b.HasOne("FMS.Models.CustomerProfile", "CustomerProfile")
                        .WithMany("Reviews")
                        .HasForeignKey("CustomerId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.Order", "Order")
                        .WithMany()
                        .HasForeignKey("OrderId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.OrderItem", "OrderItem")
                        .WithOne("Review")
                        .HasForeignKey("FMS.Models.Review", "OrderItemId", "OrderId")
                        .HasPrincipalKey("FMS.Models.OrderItem", "OrderItemId", "OrderId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("CustomerProfile");

                    b.Navigation("Order");

                    b.Navigation("OrderItem");
                });

            modelBuilder.Entity("FMS.Models.ReviewModeration", b =>
                {
                    b.HasOne("FMS.Models.User", "Admin")
                        .WithMany()
                        .HasForeignKey("AdminId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.Review", "Review")
                        .WithMany("Moderations")
                        .HasForeignKey("ReviewId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("Admin");

                    b.Navigation("Review");
                });

            modelBuilder.Entity("FMS.Models.Service", b =>
                {
                    b.HasOne("FMS.Models.Category", "Category")
                        .WithMany("Services")
                        .HasForeignKey("CategoryId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.HasOne("FMS.Models.FreelancerProfile", "FreelancerProfile")
                        .WithMany("Services")
                        .HasForeignKey("FreelancerId")
                        .OnDelete(DeleteBehavior.Restrict)
                        .IsRequired();

                    b.Navigation("Category");

                    b.Navigation("FreelancerProfile");
                });

            modelBuilder.Entity("FMS.Models.ServiceTag", b =>
                {
                    b.HasOne("FMS.Models.Service", "Service")
                        .WithMany("ServiceTags")
                        .HasForeignKey("ServiceId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.HasOne("FMS.Models.Tag", "Tag")
                        .WithMany("ServiceTags")
                        .HasForeignKey("TagId")
                        .OnDelete(DeleteBehavior.Cascade)
                        .IsRequired();

                    b.Navigation("Service");

                    b.Navigation("Tag");
                });

            modelBuilder.Entity("FMS.Models.Category", b =>
                {
                    b.Navigation("Services");
                });

            modelBuilder.Entity("FMS.Models.CustomerEnquiry", b =>
                {
                    b.Navigation("Replies");
                });

            modelBuilder.Entity("FMS.Models.CustomerProfile", b =>
                {
                    b.Navigation("JobRequests");

                    b.Navigation("Orders");

                    b.Navigation("Reviews");
                });

            modelBuilder.Entity("FMS.Models.FreelancerProfile", b =>
                {
                    b.Navigation("FreelancerSkills");

                    b.Navigation("PortfolioItems");

                    b.Navigation("Proposals");

                    b.Navigation("Services");
                });

            modelBuilder.Entity("FMS.Models.JobRequest", b =>
                {
                    b.Navigation("Milestones");

                    b.Navigation("Proposals");
                });

            modelBuilder.Entity("FMS.Models.Order", b =>
                {
                    b.Navigation("OrderItems");

                    b.Navigation("Payments");
                });

            modelBuilder.Entity("FMS.Models.OrderItem", b =>
                {
                    b.Navigation("Review");
                });

            modelBuilder.Entity("FMS.Models.Review", b =>
                {
                    b.Navigation("Moderations");
                });

            modelBuilder.Entity("FMS.Models.Service", b =>
                {
                    b.Navigation("OrderItems");

                    b.Navigation("ServiceTags");
                });

            modelBuilder.Entity("FMS.Models.Skill", b =>
                {
                    b.Navigation("FreelancerSkills");
                });

            modelBuilder.Entity("FMS.Models.Tag", b =>
                {
                    b.Navigation("ServiceTags");
                });

            modelBuilder.Entity("FMS.Models.User", b =>
                {
                    b.Navigation("CustomerProfile");

                    b.Navigation("FreelancerProfile");

                    b.Navigation("Notifications");

                    b.Navigation("ReceivedMessages");

                    b.Navigation("SentMessages");
                });
#pragma warning restore 612, 618
        }
    }
}

```
### tests/FMS.Enquiries.Checks/ReviewChecks.cs
```csharp
using System.Net;
using System.Text.RegularExpressions;
using FMS.Models;
using FMS.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

internal static class ReviewChecks
{
    public static async Task RunAsync(HttpClient customer, HttpClient other, HttpClient admin, HttpClient freelancer,
        HttpClient anonymous, DbContextOptions<DB> options, FailureInterceptor failures, Action<bool, string> check)
    {
        await using var db = new DB(options);
        db.CustomerProfiles.AddRange(new CustomerProfile { CustomerId = 1 }, new CustomerProfile { CustomerId = 2 });
        db.FreelancerProfiles.AddRange(new FreelancerProfile { FreelancerId = 4 }, new FreelancerProfile { FreelancerId = 1 });
        var category = new Category { CategoryName = "Review checks" };
        var service = new Service { FreelancerId = 4, Category = category, ServiceTitle = "Review test service", Description = "A purchased service for verification.", Price = 100, DeliveryDays = 1 };
        var selfService = new Service { FreelancerId = 1, Category = category, ServiceTitle = "Own service", Description = "A self-purchase must not be reviewed.", Price = 100, DeliveryDays = 1 };
        db.Services.AddRange(service, selfService);
        await db.SaveChangesAsync();
        Order Purchase(int owner, OrderStatus status, params Service[] services)
        {
            var order = new Order { CustomerId = owner, OrderStatus = status, TotalAmount = services.Sum(item => item.Price),
                OrderItems = services.Select(item => new OrderItem { ServiceId = item.ServiceId, UnitPrice = item.Price }).ToList() };
            db.Orders.Add(order); return order;
        }
        var completed = Purchase(1, OrderStatus.Completed, service);
        var pending = Purchase(1, OrderStatus.Pending, service);
        var cancelled = Purchase(1, OrderStatus.Cancelled, service);
        var someoneElse = Purchase(2, OrderStatus.Completed, service);
        var self = Purchase(1, OrderStatus.Completed, selfService);
        var multi = Purchase(1, OrderStatus.Completed, service, service);
        var legacy = Purchase(1, OrderStatus.Completed, service);
        await db.SaveChangesAsync();
        int Item(Order order) => order.OrderItems.First().OrderItemId;
        async Task<string> Get(HttpClient client, string path, HttpStatusCode expected = HttpStatusCode.OK)
        {
            using var response = await client.GetAsync(path);
            var html = await response.Content.ReadAsStringAsync();
            if (response.StatusCode != expected) throw new InvalidOperationException($"Review GET {path}: {(int)response.StatusCode}; {Regex.Replace(html, "<[^>]+>", " ")[..Math.Min(700, Regex.Replace(html, "<[^>]+>", " ").Length)]}");
            return html;
        }
        string Field(string html, string name) => WebUtility.HtmlDecode(Regex.Match(html, $"<input[^>]*name=\"{name}\"[^>]*value=\"([^\"]*)\"").Groups[1].Value);
        async Task<HttpResponseMessage> Post(HttpClient client, string path, string formPath, Dictionary<string, string> values)
        {
            values["__RequestVerificationToken"] = Field(await Get(client, formPath), "__RequestVerificationToken");
            return await client.PostAsync(path, new FormUrlEncodedContent(values));
        }
        Dictionary<string, string> Input(int rating = 4, string title = "Excellent collaboration") => new()
        { ["Rating"] = rating.ToString(), ["Title"] = title, ["Comment"] = "The project was delivered with clear communication." };
        async Task<Review> Record(int id)
        { await using var fresh = new DB(options); return await fresh.Reviews.AsNoTracking().SingleAsync(review => review.ReviewId == id); }
        async Task<ReviewPage> Stats(int? rating = null)
        { await using var fresh = new DB(options); return await ReviewQueries.PageAsync(ReviewQueries.Public(fresh.Reviews).Where(review => review.OrderItem.ServiceId == service.ServiceId), new ReviewFilter { Rating = rating }, "/Services/Details/" + service.ServiceId); }
        string Version(Review review) => Convert.ToBase64String(review.RowVersion);
        var servicePath = $"/Services/Details/{service.ServiceId}";
        check((await Get(anonymous, servicePath)).Contains("No reviews yet"), "Service uses a no-review state instead of zero stars");
        check((await Get(anonymous, "/Freelancers/Details/4")).Contains("No reviews yet"), "Freelancer page uses the same public no-review state");
        check((await Get(anonymous, "/")).Contains("No reviews yet"), "Home page no longer advertises a hard-coded rating");

        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync("20261116132328_CustomerEnquiryManagement");
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Reviews (OrderItemId, CustomerId, Rating, Comment, ReviewDate) VALUES ({Item(legacy)}, 1, 5, {"Legacy feedback is preserved."}, {DateTime.UtcNow.AddYears(-1)})");
        foreach (var item in multi.OrderItems)
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO Reviews (OrderItemId, CustomerId, Rating, Comment, ReviewDate) VALUES ({item.OrderItemId}, 1, 4, {"Legacy duplicate fixture"}, {DateTime.UtcNow})");
        var duplicateMigrationBlocked = false;
        try { await migrator.MigrateAsync(); } catch (SqlException exception) when (exception.Number == 50001) { duplicateMigrationBlocked = true; }
        check(duplicateMigrationBlocked, "Migration stops safely when legacy orders have duplicate item reviews");
        check(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM Reviews").SingleAsync() == 3, "Legacy duplicate preflight leaves every existing review intact");
        await db.Database.ExecuteSqlInterpolatedAsync($"DELETE review FROM Reviews AS review INNER JOIN OrderItems AS item ON item.OrderItemId = review.OrderItemId WHERE item.OrderId = {multi.OrderId}");
        await migrator.MigrateAsync();
        db.ChangeTracker.Clear();
        var legacyItemId = Item(legacy);
        var legacyReview = await db.Reviews.SingleAsync(review => review.OrderItemId == legacyItemId);
        check(legacyReview.OrderId == legacy.OrderId && legacyReview.Comment == "Legacy feedback is preserved." && legacyReview.Title == "Customer review", "Migration backfills order identity and title without losing legacy feedback");
        check(!db.Database.HasPendingModelChanges(), "Review migration snapshot matches the model");

        check((await anonymous.GetAsync("/Reviews")).StatusCode == HttpStatusCode.Unauthorized, "Review management requires authentication");
        check((await customer.GetAsync("/Reviews/Moderation")).StatusCode == HttpStatusCode.Forbidden, "Customers cannot access admin moderation");
        check((await admin.GetAsync($"/Reviews/Create?orderItemId={Item(completed)}")).StatusCode == HttpStatusCode.Forbidden, "Admins cannot create customer reviews");
        check((await other.GetAsync($"/Reviews/Create?orderItemId={Item(completed)}")).StatusCode == HttpStatusCode.NotFound, "Another customer cannot open a purchased order's review form");
        foreach (var ineligible in new[] { pending, cancelled, self })
        {
            check((await customer.GetAsync($"/Reviews/Create?orderItemId={Item(ineligible)}")).StatusCode == HttpStatusCode.BadRequest, $"Order {ineligible.OrderId} is rejected by eligibility checks");
            var rejected = await Post(customer, $"/Reviews/Create?orderItemId={Item(ineligible)}", $"/Reviews/Create?orderItemId={Item(completed)}", Input());
            check((await rejected.Content.ReadAsStringAsync()).Contains("not eligible"), "Server rechecks eligibility on submission");
        }
        var wrongOwner = await Post(other, $"/Reviews/Create?orderItemId={Item(completed)}", "/Reviews", Input());
        check(wrongOwner.StatusCode == HttpStatusCode.NotFound, "Another customer cannot post a review of an unpurchased order");
        var invalid = Input(6); invalid["Title"] = " "; invalid["Comment"] = "";
        var invalidResponse = await Post(customer, $"/Reviews/Create?orderItemId={Item(completed)}", $"/Reviews/Create?orderItemId={Item(completed)}", invalid);
        check(invalidResponse.StatusCode == HttpStatusCode.OK && (await invalidResponse.Content.ReadAsStringAsync()).Contains("between 1 and 5"), "Rating and written feedback are validated on the server");
        var create = Input(); create["CustomerId"] = "2"; create["OrderId"] = someoneElse.OrderId.ToString(); create["IsHidden"] = "true";
        var created = await Post(customer, $"/Reviews/Create?orderItemId={Item(completed)}", $"/Reviews/Create?orderItemId={Item(completed)}", create);
        check(created.StatusCode == HttpStatusCode.Redirect && (await Get(customer, "/Reviews")).Contains("Your review was saved"), "Customer receives success feedback after creating a review");
        var review = await db.Reviews.AsNoTracking().SingleAsync(entry => entry.OrderId == completed.OrderId);
        check(review.CustomerId == 1 && !review.IsHidden && review.OrderItemId == Item(completed), "Overposted ownership, order identity and moderation fields are ignored");
        var stats = await Stats();
        check(stats.PublicCount == 2 && stats.Average == 4.5 && stats.Distribution[5] == 1 && stats.Distribution[4] == 1, "Public average, count and star distribution are calculated correctly");
        foreach (var actor in new[] { other, freelancer, admin })
            check((await actor.GetAsync($"/Reviews/Edit/{review.ReviewId}")).StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden, "Only the purchasing customer can open review editing");
        foreach (var action in new[] { "Edit", "Delete" })
        {
            var denied = await Post(other, $"/Reviews/{action}/{review.ReviewId}", "/Reviews", Input());
            check(denied.StatusCode == HttpStatusCode.NotFound, $"Ownership is checked on review {action} POST");
        }
        var edit = Input(2, "<script>encoded title</script>"); edit["RowVersion"] = Version(review);
        check((await Post(customer, $"/Reviews/Edit/{review.ReviewId}", $"/Reviews/Edit/{review.ReviewId}", edit)).StatusCode == HttpStatusCode.Redirect, "Customer can edit their own review");
        var publicHtml = await Get(anonymous, servicePath);
        check(publicHtml.Contains("&lt;script&gt;") && !publicHtml.Contains("<script>encoded"), "Public review titles are safely encoded");
        var stale = await Post(customer, $"/Reviews/Edit/{review.ReviewId}", $"/Reviews/Edit/{review.ReviewId}", edit);
        check((await stale.Content.ReadAsStringAsync()).Contains("This review changed"), "Concurrent customer edit cannot overwrite a newer review");
        var tokenless = await customer.PostAsync($"/Reviews/Delete/{review.ReviewId}", new FormUrlEncodedContent(new Dictionary<string, string>()));
        check(tokenless.StatusCode == HttpStatusCode.BadRequest && (await tokenless.Content.ReadAsStringAsync()).Contains("form has expired"), "Review actions require valid anti-forgery tokens");

        async Task<HttpResponseMessage> Moderate(bool hide, string reason, string? version = null) => await Post(admin, $"/Reviews/Moderate/{review.ReviewId}", $"/Reviews/Moderate/{review.ReviewId}",
            new() { ["Hide"] = hide.ToString(), ["Reason"] = reason, ["RowVersion"] = version ?? Version(await Record(review.ReviewId)) });
        var missingReason = await Moderate(true, " ");
        check(missingReason.StatusCode == HttpStatusCode.OK && !await db.ReviewModerations.AnyAsync(), "Moderation requires a meaningful reason");
        var beforeHide = await Record(review.ReviewId);
        check((await Moderate(true, "Contains private information.")).StatusCode == HttpStatusCode.Redirect, "Admin can hide a review");
        var hidden = await Record(review.ReviewId);
        check(hidden.IsHidden && hidden.Title == beforeHide.Title && hidden.Comment == beforeHide.Comment && hidden.Rating == beforeHide.Rating, "Moderation never rewrites customer content or ratings");
        var audit = await db.ReviewModerations.AsNoTracking().SingleAsync();
        check(audit.AdminId == 3 && audit.Hidden && audit.Reason == "Contains private information." && audit.ModeratedAtUtc > DateTime.UtcNow.AddMinutes(-5), "Moderation records actor, time, action and reason");
        check((await Stats()).PublicCount == 1 && (await Stats()).Average == 5, "Hidden reviews are excluded from all public statistics");
        check(!(await Get(anonymous, servicePath)).Contains("encoded title"), "Hidden reviews do not appear on service pages");
        check(!(await Get(anonymous, "/Freelancers/Details/4")).Contains("encoded title"), "Hidden reviews do not appear on freelancer pages");
        edit = Input(3, "Edited while hidden"); edit["RowVersion"] = Version(hidden);
        await Post(customer, $"/Reviews/Edit/{review.ReviewId}", $"/Reviews/Edit/{review.ReviewId}", edit);
        check((await Record(review.ReviewId)).IsHidden && (await Stats()).PublicCount == 1, "Customer editing cannot bypass moderation");
        check((await Moderate(false, "Ready to restore.", Version(hidden))).StatusCode == HttpStatusCode.OK && (await Record(review.ReviewId)).IsHidden, "Stale moderation cannot overwrite a newer customer edit");
        check((await Moderate(false, "Private information removed.")).StatusCode == HttpStatusCode.Redirect && (await Stats()).Average == 4, "Restoration updates public statistics from current customer feedback");
        check(await db.ReviewModerations.CountAsync() == 2 && (await Get(admin, $"/Reviews/Moderate/{review.ReviewId}")).Contains("Private information removed"), "Hide and restore decisions remain in moderation history");
        check((await Get(admin, "/Reviews/Moderation?search=Edited%20while&visibility=visible")).Contains("1 matching review"), "Admin search and visibility filtering work");
        var deletePage = await Get(customer, $"/Reviews/Delete/{review.ReviewId}");
        check(deletePage.Contains("Yes, delete my review") && (await Record(review.ReviewId)).DeletedAtUtc is null, "GET deletion only displays a confirmation");
        var deleted = await Post(customer, $"/Reviews/Delete/{review.ReviewId}", $"/Reviews/Delete/{review.ReviewId}", new() { ["rowVersion"] = Version(await Record(review.ReviewId)) });
        check(deleted.StatusCode == HttpStatusCode.Redirect && !await db.Reviews.AsNoTracking().AnyAsync(entry => entry.ReviewId == review.ReviewId), "Confirmed deletion removes the review from active listings");
        check(await db.ReviewModerations.CountAsync() == 2 && await db.Reviews.IgnoreQueryFilters().AnyAsync(entry => entry.ReviewId == review.ReviewId && entry.DeletedAtUtc != null), "Deletion preserves customer content and moderation history internally");
        check((await Stats()).PublicCount == 1, "Deleted reviews are excluded from public statistics");
        check((await Post(customer, $"/Reviews/Create?orderItemId={Item(completed)}", $"/Reviews/Create?orderItemId={Item(completed)}", Input(5, "A fresh active review"))).StatusCode == HttpStatusCode.Redirect, "A deleted review does not block a new active review of the same order");
        check((await Post(customer, $"/Reviews/Create?orderItemId={Item(multi)}", $"/Reviews/Create?orderItemId={Item(multi)}", Input(3, "One review per whole order"))).StatusCode == HttpStatusCode.Redirect, "Multi-item orders can be reviewed through one purchased service");
        var duplicate = await Post(customer, $"/Reviews/Create?orderItemId={multi.OrderItems.Last().OrderItemId}", "/Reviews/Eligible", Input());
        check((await duplicate.Content.ReadAsStringAsync()).Contains("already has a review"), "Application rejects a second review through another item in the same order");
        await using (var direct = new DB(options))
        {
            direct.Reviews.Add(new Review { OrderId = multi.OrderId, OrderItemId = multi.OrderItems.Last().OrderItemId, CustomerId = 1, Rating = 1, Title = "Database duplicate", Comment = "Must be rejected by the database." });
            var blocked = false;
            try { await direct.SaveChangesAsync(); } catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 }) { blocked = true; }
            check(blocked, "Database enforces uniqueness across different items of the same order");
        }
        await using (var first = new DB(options))
        await using (var second = new DB(options))
        {
            var left = await first.Reviews.SingleAsync(entry => entry.OrderId == completed.OrderId);
            var right = await second.Reviews.SingleAsync(entry => entry.OrderId == completed.OrderId);
            left.Title = "Concurrent winner"; await first.SaveChangesAsync();
            right.IsHidden = true;
            second.ReviewModerations.Add(new ReviewModeration { Review = right, AdminId = 3, Hidden = true, Reason = "Concurrent decision", ModeratedAtUtc = DateTime.UtcNow });
            var blocked = false;
            try { await second.SaveChangesAsync(); } catch (DbUpdateConcurrencyException) { blocked = true; }
            check(blocked && await db.ReviewModerations.CountAsync() == 2, "Concurrent moderation rolls back its audit entry with the failed update");
        }
        var failedOrder = Purchase(1, OrderStatus.Completed, service); await db.SaveChangesAsync();
        var createForm = await Get(customer, $"/Reviews/Create?orderItemId={Item(failedOrder)}");
        var failedInput = Input(5, "Preserve this typed review"); failedInput["__RequestVerificationToken"] = Field(createForm, "__RequestVerificationToken");
        failures.FailWrites = true;
        var failed = await customer.PostAsync($"/Reviews/Create?orderItemId={Item(failedOrder)}", new FormUrlEncodedContent(failedInput));
        failures.FailWrites = false;
        var failedHtml = await failed.Content.ReadAsStringAsync();
        check(failed.StatusCode == HttpStatusCode.OK && failedHtml.Contains("could not be saved") && failedHtml.Contains("Preserve this typed review"), "Database failure preserves entered review text with helpful feedback");
        check(!await db.Reviews.AnyAsync(entry => entry.OrderId == failedOrder.OrderId), "Failed submissions do not leave a partial review");

        for (var index = 0; index < 12; index++)
        {
            var order = Purchase(1, OrderStatus.Completed, service); await db.SaveChangesAsync();
            db.Reviews.Add(new Review { OrderId = order.OrderId, OrderItemId = Item(order), CustomerId = 1, Rating = 2, Title = $"Paged review {index}", Comment = "Pagination verification feedback." });
            await db.SaveChangesAsync();
        }
        check((await Get(anonymous, servicePath + "?rating=2&page=999&sort=highest")).Contains("Page 2 of 2"), "Rating filters and pagination preserve parameters and clamp page ranges");
        check((await Stats(2)).PublicCount == 15 && (await Stats(2)).Distribution[2] == 12, "Filtering does not distort the overall public rating distribution");
        var top = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews), new ReviewFilter { Sort = "highest" }, servicePath);
        check(top.Reviews[0].Rating == 5, "Highest-rating sort puts the highest reviews first");
        check(!(await Get(freelancer, "/Reviews")).Contains("Edit review"), "Freelancers can read reviews without customer edit controls");
        check(!(await Get(other, "/Reviews")).Contains("Paged review"), "Customer review management remains scoped to its owner");
        failures.FailReads = true;
        var unavailable = await anonymous.GetAsync(servicePath);
        failures.FailReads = false;
        check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable && (await unavailable.Content.ReadAsStringAsync()).Contains("temporarily unavailable"), "Public review database failures show a helpful 503 page");
    }
}

```
## Exact changes to existing files
The paths and unified diff context below identify where every edit belongs. Lines beginning + are added; lines beginning - are replaced/removed. EF metadata is included rather than abbreviated.
```diff
diff --git a/FMS/Controllers/HomeController.cs b/FMS/Controllers/HomeController.cs
index d3617fc..1d4d952 100644
--- a/FMS/Controllers/HomeController.cs
+++ b/FMS/Controllers/HomeController.cs
@@ -1,13 +1,19 @@
 ﻿using FMS.Models;
 using Microsoft.AspNetCore.Mvc;
+using FMS.Services;
 using Microsoft.EntityFrameworkCore;
 
 namespace FMS.Controllers
 {
     public class HomeController(DB db) : Controller
     {
+        [TypeFilter(typeof(ReviewErrorFilter))]
         public async Task<IActionResult> Index()
         {
+            var ratings = await ReviewQueries.Public(db.Reviews).GroupBy(review => 1)
+                .Select(group => new { Count = group.Count(), Average = group.Average(review => (double)review.Rating) }).SingleOrDefaultAsync();
+            ViewData["PublicReviewAverage"] = ratings?.Average;
+            ViewData["PublicReviewCount"] = ratings?.Count ?? 0;
             var services = await db.Services
                 .AsNoTracking()
                 .Where(service => service.ServiceStatus == ServiceStatus.Active)
diff --git a/FMS/Controllers/ServicesController.cs b/FMS/Controllers/ServicesController.cs
index 4beb7a7..b13c1c3 100644
--- a/FMS/Controllers/ServicesController.cs
+++ b/FMS/Controllers/ServicesController.cs
@@ -1,5 +1,6 @@
 using System.Security.Claims;
 using FMS.Models;
+using FMS.Services;
 using Microsoft.AspNetCore.Authorization;
 using Microsoft.AspNetCore.Mvc;
 using Microsoft.EntityFrameworkCore;
@@ -55,7 +56,8 @@ public sealed class ServicesController(DB db) : Controller
 
     [AllowAnonymous]
     [HttpGet]
-    public async Task<IActionResult> Details(int id)
+    [TypeFilter(typeof(ReviewErrorFilter))]
+    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
     {
         var service = await db.Services
             .AsNoTracking()
@@ -76,7 +78,8 @@ public sealed class ServicesController(DB db) : Controller
             return NotFound();
         }
 
-        return View(new ServiceDetailsViewModel { Service = service, IsOwner = isOwner });
+        return View(new ServiceDetailsViewModel { Service = service, IsOwner = isOwner,
+            Reviews = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem.ServiceId == id), filter, $"/Services/Details/{id}") });
     }
 
     [Authorize(Roles = nameof(UserRole.Freelancer))]
diff --git a/FMS/Models/DB.cs b/FMS/Models/DB.cs
index a790445..7093f94 100644
--- a/FMS/Models/DB.cs
+++ b/FMS/Models/DB.cs
@@ -13,6 +13,7 @@ public class DB(DbContextOptions options) : DbContext(options)
     public DbSet<OrderItem> OrderItems { get; set; } = null!;
     public DbSet<Payment> Payments { get; set; } = null!;
     public DbSet<Review> Reviews { get; set; } = null!;
+    public DbSet<ReviewModeration> ReviewModerations { get; set; } = null!;
     public DbSet<Message> Messages { get; set; } = null!;
     public DbSet<Portfolio> Portfolios { get; set; } = null!;
     public DbSet<Notification> Notifications { get; set; } = null!;
@@ -173,11 +174,19 @@ public class DB(DbContextOptions options) : DbContext(options)
 
         modelBuilder.Entity<Review>(entity =>
         {
+            entity.Property(review => review.Title).HasMaxLength(120).IsRequired();
             entity.Property(review => review.Comment).HasMaxLength(2000);
-            entity.HasIndex(review => review.OrderItemId).IsUnique();
+            entity.Property(review => review.RowVersion).IsRowVersion();
+            entity.HasQueryFilter(review => review.DeletedAtUtc == null);
+            entity.HasIndex(review => review.OrderId).IsUnique().HasFilter("[DeletedAtUtc] IS NULL");
+            entity.HasIndex(review => review.OrderItemId).IsUnique().HasFilter("[DeletedAtUtc] IS NULL");
+            entity.HasIndex(review => new { review.OrderItemId, review.OrderId }).IsUnique().HasFilter("[DeletedAtUtc] IS NULL");
+            entity.HasOne(review => review.Order).WithMany()
+                .HasForeignKey(review => review.OrderId).OnDelete(DeleteBehavior.Restrict);
             entity.HasOne(review => review.OrderItem)
                 .WithOne(item => item.Review)
-                .HasForeignKey<Review>(review => review.OrderItemId)
+                .HasForeignKey<Review>(review => new { review.OrderItemId, review.OrderId })
+                .HasPrincipalKey<OrderItem>(item => new { item.OrderItemId, item.OrderId })
                 .OnDelete(DeleteBehavior.Cascade);
             entity.HasOne(review => review.CustomerProfile)
                 .WithMany(profile => profile.Reviews)
@@ -187,6 +196,15 @@ public class DB(DbContextOptions options) : DbContext(options)
                 "CK_Reviews_Rating", "[Rating] >= 1 AND [Rating] <= 5"));
         });
 
+        modelBuilder.Entity<ReviewModeration>(entity =>
+        {
+            entity.Property(entry => entry.Reason).HasMaxLength(500).IsRequired();
+            entity.HasOne(entry => entry.Review).WithMany(review => review.Moderations)
+                .HasForeignKey(entry => entry.ReviewId).OnDelete(DeleteBehavior.Restrict);
+            entity.HasOne(entry => entry.Admin).WithMany()
+                .HasForeignKey(entry => entry.AdminId).OnDelete(DeleteBehavior.Restrict);
+        });
+
         modelBuilder.Entity<Message>(entity =>
         {
             entity.Property(message => message.MessageContent).HasMaxLength(8000).IsRequired();
@@ -478,14 +496,22 @@ public enum PaymentStatus
 public class Review
 {
     public int ReviewId { get; set; }
+    public int OrderId { get; set; }
     public int OrderItemId { get; set; }
     public int CustomerId { get; set; }
     public int Rating { get; set; }
+    public string Title { get; set; } = "Customer review";
     public string? Comment { get; set; }
     public DateTime ReviewDate { get; set; } = DateTime.UtcNow;
+    public DateTime? UpdatedAtUtc { get; set; }
+    public DateTime? DeletedAtUtc { get; set; }
+    public bool IsHidden { get; set; }
+    public byte[] RowVersion { get; set; } = [];
 
+    public Order Order { get; set; } = null!;
     public OrderItem OrderItem { get; set; } = null!;
     public CustomerProfile CustomerProfile { get; set; } = null!;
+    public ICollection<ReviewModeration> Moderations { get; set; } = new List<ReviewModeration>();
 }
 
 public class Message
diff --git a/FMS/Models/Migrations/DBModelSnapshot.cs b/FMS/Models/Migrations/DBModelSnapshot.cs
index 0552465..758fd88 100644
--- a/FMS/Models/Migrations/DBModelSnapshot.cs
+++ b/FMS/Models/Migrations/DBModelSnapshot.cs
@@ -598,6 +598,15 @@ namespace FMS.Models.Migrations
                     b.Property<int>("CustomerId")
                         .HasColumnType("int");
 
+                    b.Property<DateTime?>("DeletedAtUtc")
+                        .HasColumnType("datetime2");
+
+                    b.Property<bool>("IsHidden")
+                        .HasColumnType("bit");
+
+                    b.Property<int>("OrderId")
+                        .HasColumnType("int");
+
                     b.Property<int>("OrderItemId")
                         .HasColumnType("int");
 
@@ -607,12 +616,35 @@ namespace FMS.Models.Migrations
                     b.Property<DateTime>("ReviewDate")
                         .HasColumnType("datetime2");
 
+                    b.Property<byte[]>("RowVersion")
+                        .IsConcurrencyToken()
+                        .IsRequired()
+                        .ValueGeneratedOnAddOrUpdate()
+                        .HasColumnType("rowversion");
+
+                    b.Property<string>("Title")
+                        .IsRequired()
+                        .HasMaxLength(120)
+                        .HasColumnType("nvarchar(120)");
+
+                    b.Property<DateTime?>("UpdatedAtUtc")
+                        .HasColumnType("datetime2");
+
                     b.HasKey("ReviewId");
 
                     b.HasIndex("CustomerId");
 
+                    b.HasIndex("OrderId")
+                        .IsUnique()
+                        .HasFilter("[DeletedAtUtc] IS NULL");
+
                     b.HasIndex("OrderItemId")
-                        .IsUnique();
+                        .IsUnique()
+                        .HasFilter("[DeletedAtUtc] IS NULL");
+
+                    b.HasIndex("OrderItemId", "OrderId")
+                        .IsUnique()
+                        .HasFilter("[DeletedAtUtc] IS NULL");
 
                     b.ToTable("Reviews", t =>
                         {
@@ -620,6 +652,40 @@ namespace FMS.Models.Migrations
                         });
                 });
 
+            modelBuilder.Entity("FMS.Models.ReviewModeration", b =>
+                {
+                    b.Property<int>("ReviewModerationId")
+                        .ValueGeneratedOnAdd()
+                        .HasColumnType("int");
+
+                    SqlServerPropertyBuilderExtensions.UseIdentityColumn(b.Property<int>("ReviewModerationId"));
+
+                    b.Property<int>("AdminId")
+                        .HasColumnType("int");
+
+                    b.Property<bool>("Hidden")
+                        .HasColumnType("bit");
+
+                    b.Property<DateTime>("ModeratedAtUtc")
+                        .HasColumnType("datetime2");
+
+                    b.Property<string>("Reason")
+                        .IsRequired()
+                        .HasMaxLength(500)
+                        .HasColumnType("nvarchar(500)");
+
+                    b.Property<int>("ReviewId")
+                        .HasColumnType("int");
+
+                    b.HasKey("ReviewModerationId");
+
+                    b.HasIndex("AdminId");
+
+                    b.HasIndex("ReviewId");
+
+                    b.ToTable("ReviewModerations");
+                });
+
             modelBuilder.Entity("FMS.Models.Service", b =>
                 {
                     b.Property<int>("ServiceId")
@@ -1001,17 +1067,45 @@ namespace FMS.Models.Migrations
                         .OnDelete(DeleteBehavior.Restrict)
                         .IsRequired();
 
+                    b.HasOne("FMS.Models.Order", "Order")
+                        .WithMany()
+                        .HasForeignKey("OrderId")
+                        .OnDelete(DeleteBehavior.Restrict)
+                        .IsRequired();
+
                     b.HasOne("FMS.Models.OrderItem", "OrderItem")
                         .WithOne("Review")
-                        .HasForeignKey("FMS.Models.Review", "OrderItemId")
+                        .HasForeignKey("FMS.Models.Review", "OrderItemId", "OrderId")
+                        .HasPrincipalKey("FMS.Models.OrderItem", "OrderItemId", "OrderId")
                         .OnDelete(DeleteBehavior.Cascade)
                         .IsRequired();
 
                     b.Navigation("CustomerProfile");
 
+                    b.Navigation("Order");
+
                     b.Navigation("OrderItem");
                 });
 
+            modelBuilder.Entity("FMS.Models.ReviewModeration", b =>
+                {
+                    b.HasOne("FMS.Models.User", "Admin")
+                        .WithMany()
+                        .HasForeignKey("AdminId")
+                        .OnDelete(DeleteBehavior.Restrict)
+                        .IsRequired();
+
+                    b.HasOne("FMS.Models.Review", "Review")
+                        .WithMany("Moderations")
+                        .HasForeignKey("ReviewId")
+                        .OnDelete(DeleteBehavior.Restrict)
+                        .IsRequired();
+
+                    b.Navigation("Admin");
+
+                    b.Navigation("Review");
+                });
+
             modelBuilder.Entity("FMS.Models.Service", b =>
                 {
                     b.HasOne("FMS.Models.Category", "Category")
@@ -1099,6 +1193,11 @@ namespace FMS.Models.Migrations
                     b.Navigation("Review");
                 });
 
+            modelBuilder.Entity("FMS.Models.Review", b =>
+                {
+                    b.Navigation("Moderations");
+                });
+
             modelBuilder.Entity("FMS.Models.Service", b =>
                 {
                     b.Navigation("OrderItems");
diff --git a/FMS/Models/ServiceForms.cs b/FMS/Models/ServiceForms.cs
index f0ff32b..f98648d 100644
--- a/FMS/Models/ServiceForms.cs
+++ b/FMS/Models/ServiceForms.cs
@@ -45,4 +45,5 @@ public sealed class ServiceDetailsViewModel
 {
     public required Service Service { get; set; }
     public bool IsOwner { get; set; }
+    public ReviewPage Reviews { get; set; } = new();
 }
diff --git a/FMS/Views/Account/Dashboard.cshtml b/FMS/Views/Account/Dashboard.cshtml
index a15f0e6..97a866f 100644
--- a/FMS/Views/Account/Dashboard.cshtml
+++ b/FMS/Views/Account/Dashboard.cshtml
@@ -44,6 +44,7 @@
             <p class="back-home"><a href="/Services">Explore the service catalog</a> <span aria-hidden="true">&#8594;</span></p>
             <p class="back-home"><a href="/Jobs">Browse open marketing jobs</a> <span aria-hidden="true">&#8594;</span></p>
             <p class="back-home"><a href="/Jobs/MyProposals">View my proposals</a> <span aria-hidden="true">&#8594;</span></p>
+            <p class="back-home"><a href="/Reviews">View customer reviews of my services</a> <span aria-hidden="true">&#8594;</span></p>
         }
         else
         {
@@ -113,6 +114,11 @@
                     <p><strong>A question along the way?</strong> Get help with your account, projects, or payments and follow every reply in one place.</p>
                     <a href="/Enquiries">My enquiries <span aria-hidden="true">&#8599;</span></a>
                 </section>
+                <section class="customer-profile-note" aria-label="Customer reviews">
+                    <span class="customer-profile-note-icon" aria-hidden="true">&#9733;</span>
+                    <p><strong>How was your last collaboration?</strong> Review completed purchases and manage the feedback you have shared.</p>
+                    <a href="/Reviews">My reviews <span aria-hidden="true">&#8599;</span></a>
+                </section>
                 <a class="customer-home-link" href="/">Back to FMS home</a>
             </div>
         }
diff --git a/FMS/Views/Admin/Index.cshtml b/FMS/Views/Admin/Index.cshtml
index 70fd6e3..7a799fb 100644
--- a/FMS/Views/Admin/Index.cshtml
+++ b/FMS/Views/Admin/Index.cshtml
@@ -21,6 +21,7 @@
         <span class="admin-header-label">ADMINISTRATION</span>
         <div class="admin-header-actions">
             <a href="/Enquiries">Customer enquiries</a>
+            <a href="/Reviews/Moderation">Review moderation</a>
             <span>@User.Identity?.Name</span>
             <form method="post" action="/Account/Logout">
                 @Html.AntiForgeryToken()
diff --git a/FMS/Views/Home/Index.cshtml b/FMS/Views/Home/Index.cshtml
index 4ca5efa..71cf9d6 100644
--- a/FMS/Views/Home/Index.cshtml
+++ b/FMS/Views/Home/Index.cshtml
@@ -77,7 +77,11 @@
             <span>MADE FOR THE WAY YOU WORK</span>
             <p><strong>One great connection</strong> can change everything.</p>
             <div class="trust-stat"><strong>140+</strong><span>creative fields</span></div>
-            <div class="trust-stat"><strong>4.9<span class="rating-star">★</span></strong><span>average project rating</span></div>
+            <div class="trust-stat">
+                @if (ViewData["PublicReviewAverage"] is double average)
+                { <strong>@average.ToString("0.0")<span class="rating-star" aria-hidden="true">&#9733;</span></strong><span>from @ViewData["PublicReviewCount"] public reviews</span> }
+                else { <strong>No reviews yet</strong><span>customer feedback</span> }
+            </div>
             <div class="trust-stat"><strong>24/7</strong><span>ideas in motion</span></div>
         </section>
 
@@ -126,4 +130,4 @@
     <footer class="site-footer" id="join"><a class="wordmark footer-wordmark" href="/">fms<span>.</span></a><span>Good work happens together.</span><span>© 2026 FMS Marketplace</span></footer>
     <script src="/js/site.js"></script>
 </body>
-</html>
\ No newline at end of file
+</html>
diff --git a/FMS/Views/Services/Details.cshtml b/FMS/Views/Services/Details.cshtml
index 8267d9b..76383d2 100644
--- a/FMS/Views/Services/Details.cshtml
+++ b/FMS/Views/Services/Details.cshtml
@@ -13,6 +13,10 @@
     <link rel="stylesheet" href="/css/accounts.css" />
     <link rel="stylesheet" href="/css/jobs.css" />
     <link rel="stylesheet" href="/css/services.css" />
+    <link rel="preconnect" href="https://fonts.googleapis.com" />
+    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin />
+    <link href="https://fonts.googleapis.com/css2?family=DM+Sans:wght@400;500;600;700&family=Manrope:wght@400;500;600;700;800&display=swap" rel="stylesheet" />
+    <link rel="stylesheet" href="/css/reviews.css" />
 </head>
 <body class="workspace-page">
     <header class="workspace-header">
@@ -42,7 +46,7 @@
                 }
             </div>
             <h1>@service.ServiceTitle</h1>
-            <p class="service-byline">Offered by <strong>@service.FreelancerProfile.User.FullName</strong></p>
+            <p class="service-byline">Offered by <a class="jobs-text-link" href="/Freelancers/Details/@service.FreelancerId">@service.FreelancerProfile.User.FullName</a></p>
             <div class="service-detail-meta">
                 <div><span>Starting at</span><strong>@service.Price.ToString("C")</strong></div>
                 <div><span>Delivery</span><strong>@service.DeliveryDays day@(service.DeliveryDays == 1 ? "" : "s")</strong></div>
@@ -77,6 +81,7 @@
                 </div>
             }
         </article>
+        @await Html.PartialAsync("~/Views/Shared/_ReviewList.cshtml", Model.Reviews)
     </main>
 </body>
 </html>
diff --git a/tests/FMS.Enquiries.Checks/Program.cs b/tests/FMS.Enquiries.Checks/Program.cs
index b021b24..6a41d53 100644
--- a/tests/FMS.Enquiries.Checks/Program.cs
+++ b/tests/FMS.Enquiries.Checks/Program.cs
@@ -21,7 +21,9 @@ using Microsoft.Extensions.Options;
 
 // A real HTTP/SQL Server check runner with no extra test packages.
 // Uses an isolated LocalDB database; never opens the application's FMS_DB database.
-var repository = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
+var repository = AppContext.BaseDirectory;
+while (!File.Exists(Path.Combine(repository, "FMS/FMS.csproj")))
+    repository = Directory.GetParent(repository)?.FullName ?? throw new InvalidOperationException("Cannot locate the FMS repository.");
 var databaseName = $"FMS_EnquiryChecks_{Guid.NewGuid():N}";
 var databaseFile = Path.GetFullPath(Path.Combine(repository, "tests/FMS.Enquiries.Checks/obj", databaseName + ".mdf"));
 var connection = $"Server=(LocalDB)\\MSSQLLocalDB;Database={databaseName};AttachDbFilename={databaseFile};Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15";
@@ -223,6 +225,7 @@ try
     Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable && (await unavailable.Content.ReadAsStringAsync()).Contains("temporarily unavailable"), "Database read failure renders a friendly 503 page");
     Check((await Get(customer, "/css/enquiries.css")).Contains(".enquiry-stats"), "Enquiry stylesheet is served");
     Check((await Get(customer, "/js/enquiries.js")).Contains("data-enquiry-form"), "Enquiry interaction script is served");
+    await ReviewChecks.RunAsync(customer, other, admin, freelancer, anonymous, options, failures, Check);
     Console.WriteLine($"\nAll {assertions} checks passed.");
     completed = true;
 }
@@ -254,8 +257,10 @@ public sealed class FailureInterceptor : DbCommandInterceptor
     public bool FailWrites { get; set; }
     public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
     {
-        if (FailReads || (FailWrites && command.CommandText.Contains("[EnquiryReplies]", StringComparison.Ordinal)
-            && (command.CommandText.Contains("INSERT ", StringComparison.Ordinal) || command.CommandText.Contains("MERGE ", StringComparison.Ordinal))))
+        if (FailReads || (FailWrites && (command.CommandText.Contains("[EnquiryReplies]", StringComparison.Ordinal)
+            || command.CommandText.Contains("[Reviews]", StringComparison.Ordinal) || command.CommandText.Contains("[ReviewModerations]", StringComparison.Ordinal))
+            && (command.CommandText.Contains("INSERT ", StringComparison.Ordinal) || command.CommandText.Contains("MERGE ", StringComparison.Ordinal)
+                || command.CommandText.Contains("UPDATE ", StringComparison.Ordinal))))
             throw new TimeoutException("Simulated database failure for enquiry verification.");
         return ValueTask.FromResult(result);
     }
```
