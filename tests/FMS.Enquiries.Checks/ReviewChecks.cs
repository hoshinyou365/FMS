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
        db.FreelancerProfiles.AddRange(new FreelancerProfile { FreelancerId = 4, HourlyRate = 120 }, new FreelancerProfile { FreelancerId = 1 });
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
        { await using var fresh = new DB(options); return await ReviewQueries.PageAsync(ReviewQueries.Public(fresh.Reviews).Where(review => review.OrderItem!.ServiceId == service.ServiceId), new ReviewFilter { Rating = rating }, "/Services/Details/" + service.ServiceId); }
        string Version(Review review) => Convert.ToBase64String(review.RowVersion);
        var servicePath = $"/Services/Details/{service.ServiceId}";
        const string directoryPath = "/Freelancers/FindFreelancers";
        const string writeReviewButton = "href=\"/Reviews/Eligible\">Write a review</a>";
        check((await Get(anonymous, servicePath)).Contains("No reviews yet"), "Service uses a no-review state instead of zero stars");
        check((await Get(anonymous, "/Freelancers/Details/4")).Contains("No reviews yet"), "Freelancer page uses the same public no-review state");
        var emptyMyReviews = await Get(customer, "/Reviews");
        check(emptyMyReviews.Contains(writeReviewButton) && !emptyMyReviews.Contains("id=\"ratings-reviews\""),
            "A client with no written reviews sees the write action without an empty summary panel");
        var emptyDirectory = await Get(customer, directoryPath);
        check(emptyDirectory.Contains("No ratings yet") && emptyDirectory.Contains($"RM {120m:N2} / hour"),
            "Directory cards distinguish missing public ratings from available hourly rates");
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
        check(invalidResponse.StatusCode == HttpStatusCode.OK && (await invalidResponse.Content.ReadAsStringAsync()).Contains("between 1 and 5"), "Star ratings are validated on the server");
        var create = Input(); create["CustomerId"] = "2"; create["OrderId"] = someoneElse.OrderId.ToString(); create["IsHidden"] = "true";
        var created = await Post(customer, $"/Reviews/Create?orderItemId={Item(completed)}", $"/Reviews/Create?orderItemId={Item(completed)}", create);
        check(created.StatusCode == HttpStatusCode.Redirect && (await Get(customer, "/Reviews")).Contains("Your review was saved"), "Customer receives success feedback after creating a review");
        var review = await db.Reviews.AsNoTracking().SingleAsync(entry => entry.OrderId == completed.OrderId);
        check(review.CustomerId == 1 && !review.IsHidden && review.OrderItemId == Item(completed), "Overposted ownership, order identity and moderation fields are ignored");
        const string freelancerRecipient = """<p class="review-recipient">\s*Reviewed\s*<a [^>]*href="/Freelancers/Details/4">Test Freelancer 4</a>""";
        var myReviews = await Get(customer, "/Reviews?rating=4");
        check(Regex.IsMatch(myReviews, freelancerRecipient),
            "A service review names its recipient and links to the freelancer's profile");
        check(myReviews.Contains(writeReviewButton) && !myReviews.Contains("class=\"review-summary\"")
            && (await Get(customer, servicePath)).Contains("class=\"review-summary\""),
            "Clients can write reviews from My Reviews while the rating summary remains visible on service pages");
        var ownRatingHtml = await Get(customer, servicePath + "?rating=1");
        check(ownRatingHtml.Contains("Your latest review") && ownRatingHtml.Contains($"/Reviews/Edit/{review.ReviewId}")
            && ownRatingHtml.Contains("No matching reviews"), "The owner's rating and edit action persist when browsing another rating");
        check(!(await Get(anonymous, servicePath)).Contains("Write a review")
            && !(await Get(other, servicePath)).Contains($"/Reviews/Edit/{review.ReviewId}"), "Public review actions respect purchase and review ownership");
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
        var directoryWithHiddenReview = await Get(customer, directoryPath);
        check(directoryWithHiddenReview.Contains($"{5d:0.0} out of 5") && directoryWithHiddenReview.Contains(">1 rating</span>"),
            "Directory ratings exclude moderated reviews");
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
        check(await db.ReviewModerations.IgnoreQueryFilters().CountAsync() == 2 && await db.Reviews.IgnoreQueryFilters().AnyAsync(entry => entry.ReviewId == review.ReviewId && entry.DeletedAtUtc != null), "Deletion preserves customer content and moderation history internally");
        check((await Stats()).PublicCount == 1, "Deleted reviews are excluded from public statistics");
        check((await Post(customer, $"/Reviews/Create?orderItemId={Item(completed)}", $"/Reviews/Create?orderItemId={Item(completed)}", Input(5, "A fresh active review"))).StatusCode == HttpStatusCode.Redirect, "A deleted review does not block a new active review of the same order");
        check((await Post(customer, $"/Reviews/Create?orderItemId={Item(multi)}", $"/Reviews/Create?orderItemId={Item(multi)}", Input(3, "One review per whole order"))).StatusCode == HttpStatusCode.Redirect, "Multi-item orders can be reviewed through one purchased service");
        var duplicate = await Post(customer, $"/Reviews/Create?orderItemId={multi.OrderItems.Last().OrderItemId}", "/Reviews/Eligible", Input());
        check((await duplicate.Content.ReadAsStringAsync()).Contains("already has a review"), "Application rejects a second review through another item in the same order");
        await using (var direct = new DB(options))
        {
            direct.Reviews.Add(new Review { OrderId = multi.OrderId, OrderItemId = multi.OrderItems.Last().OrderItemId, CustomerId = 1, AuthorUserId = 1, Rating = 1, Title = "Database duplicate", Comment = "Must be rejected by the database." });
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
            check(blocked && await db.ReviewModerations.IgnoreQueryFilters().CountAsync() == 2, "Concurrent moderation rolls back its audit entry with the failed update");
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
            db.Reviews.Add(new Review { OrderId = order.OrderId, OrderItemId = Item(order), CustomerId = 1, AuthorUserId = 1, Rating = 2, Title = $"Paged review {index}", Comment = index == 11
                ? string.Concat(Enumerable.Repeat("The work was delivered on time, and the project updates were clear and easy to follow. ", 10))
                : "Pagination verification feedback." });
            await db.SaveChangesAsync();
        }
        check((await Get(anonymous, servicePath + "?rating=2&page=999&sort=highest")).Contains("Page 2 of 2"), "Rating filters and pagination preserve parameters and clamp page ranges");
        check((await Stats(2)).PublicCount == 15 && (await Stats(2)).Distribution[2] == 12, "Filtering does not distort the overall public rating distribution");
        var top = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews), new ReviewFilter { Sort = "highest" }, servicePath);
        check(top.Reviews[0].Rating == 5, "Highest-rating sort puts the highest reviews first");
        check(!(await Get(freelancer, "/Reviews")).Contains("Edit review"), "Freelancers can read reviews without customer edit controls");
        check(!(await Get(other, "/Reviews")).Contains("Paged review"), "Customer review management remains scoped to its owner");

        var ratingOnlyPath = $"/Reviews/Create?orderItemId={Item(someoneElse)}";
        var canWrite = await Get(other, servicePath);
        check(canWrite.Contains("Write a review") && canWrite.Contains(ratingOnlyPath), "Service reviews link eligible customers to the existing submission flow");
        var ratingOnly = await Post(other, ratingOnlyPath, ratingOnlyPath, new() { ["Rating"] = "3" });
        var ratingOnlyReview = await db.Reviews.AsNoTracking().SingleOrDefaultAsync(entry => entry.OrderId == someoneElse.OrderId);
        check(ratingOnly.StatusCode == HttpStatusCode.Redirect && ratingOnlyReview is { Rating: 3, Title: "", Comment: null },
            "An eligible customer can submit a star rating without written feedback");
        var ratingOnlyEdit = $"/Reviews/Edit/{ratingOnlyReview!.ReviewId}";
        var editedRatingOnly = await Post(other, ratingOnlyEdit, ratingOnlyEdit, new()
        { ["Rating"] = "5", ["RowVersion"] = Version(ratingOnlyReview) });
        check(editedRatingOnly.StatusCode == HttpStatusCode.Redirect && (await Record(ratingOnlyReview.ReviewId)).Rating == 5,
            "The existing edit flow accepts a star rating without written feedback");
        var reviewedPage = await Get(other, servicePath);
        check(reviewedPage.Contains(ratingOnlyEdit) && !reviewedPage.Contains("Write a review"),
            "An already-reviewed purchase offers editing in place of a duplicate submission action");

        var project = new JobRequest
        {
            CustomerId = 2, HiredFreelancerId = 4, Title = "Project review fixture", Description = "Completed collaboration.",
            Status = JobRequestStatus.Closed, FinalSubmittedAtUtc = DateTime.UtcNow, ProjectApprovedAtUtc = DateTime.UtcNow
        };
        db.JobProposals.Add(new JobProposal
        {
            JobRequest = project, FreelancerId = 4, CoverLetter = "Project proposal", BidAmount = 100, EstimatedDays = 1,
            Status = JobApplicationStatus.Accepted
        });
        await db.SaveChangesAsync();
        const string profilePath = "/Freelancers/Details/4";
        var projectPath = $"/Reviews/CreateProject?jobRequestId={project.JobRequestId}";
        check(!(await Get(other, profilePath)).Contains(projectPath), "Freelancer profiles wait for verified payment before offering project reviews");
        db.ProjectPayments.Add(new ProjectPayment
        {
            JobRequest = project, CustomerId = 2, FreelancerId = 4, Amount = 100,
            PaymentMethod = PaymentMethod.OnlineBanking, PaymentStatus = PaymentStatus.Successful,
            TransactionReference = "PROJECT-REVIEW-TEST", VerifiedAtUtc = DateTime.UtcNow, VerifiedByAdminId = 3
        });
        await db.SaveChangesAsync();
        check((await Get(other, profilePath)).Contains(projectPath), "Freelancer profiles offer a review for an eligible project");
        var workspacePath = $"/Jobs/Workspace/{project.JobRequestId}";
        check(!(await Get(freelancer, workspacePath)).Contains(projectPath)
            && (await Get(other, workspacePath)).Contains(projectPath)
            && !(await Get(freelancer, "/Reviews")).Contains("Write a review"),
            "Review creation is offered to the client from the completed workspace");
        check((await freelancer.GetAsync("/Reviews/Eligible")).StatusCode == HttpStatusCode.Forbidden
            && (await freelancer.GetAsync(projectPath)).StatusCode == HttpStatusCode.Forbidden
            && (await Post(freelancer, projectPath, "/Reviews", new() { ["Rating"] = "1" })).StatusCode == HttpStatusCode.Forbidden
            && !await db.Reviews.AnyAsync(entry => entry.JobRequestId == project.JobRequestId && entry.AuthorUserId == 4),
            "Freelancers cannot use the review picker, open a project form, or submit a client rating directly");
        var tasks = await ProjectTasks.ForAsync(db, db.JobRequests.Where(job => job.JobRequestId == project.JobRequestId),
            customer: false, userId: 4);
        check(tasks[project.JobRequestId].Url == workspacePath && !tasks[project.JobRequestId].YourTurn,
            "Completed project tasks send freelancers back to the workspace without asking for a review");
        var projectRating = await Post(other, projectPath, projectPath, new() { ["Rating"] = "4" });
        var projectReview = await db.Reviews.AsNoTracking().SingleAsync(entry => entry.JobRequestId == project.JobRequestId);
        var projectEdit = $"/Reviews/Edit/{projectReview.ReviewId}";
        check(projectRating.Headers.Location?.OriginalString == $"/Jobs/Workspace/{project.JobRequestId}"
            && (await Get(other, profilePath)).Contains(projectEdit), "Project rating submission returns to the workspace and updates the profile action");
        check(Regex.IsMatch(await Get(other, "/Reviews?rating=4"), freelancerRecipient),
            "A client project review links to the hired freelancer");
        var legacyClientReview = new Review
        {
            JobRequestId = project.JobRequestId, CustomerId = 2, AuthorUserId = 4,
            Rating = 1, Title = "Earlier feedback about the client"
        };
        db.Reviews.Add(legacyClientReview);
        await db.SaveChangesAsync();
        var legacyEdit = $"/Reviews/Edit/{legacyClientReview.ReviewId}";
        var legacyReviews = await Get(freelancer, "/Reviews?rating=1");
        check(legacyReviews.Contains(legacyClientReview.Title)
            && !legacyReviews.Contains(legacyEdit) && !(await Get(freelancer, workspacePath)).Contains(legacyEdit)
            && (await freelancer.GetAsync(legacyEdit)).StatusCode == HttpStatusCode.Forbidden
            && (await Post(freelancer, legacyEdit, "/Reviews", new()
                { ["Rating"] = "5", ["RowVersion"] = Version(legacyClientReview) })).StatusCode == HttpStatusCode.Forbidden
            && (await Record(legacyClientReview.ReviewId)).Rating == 1,
            "Freelancers can see historical reviews of clients but cannot edit them");
        var editedProject = await Post(other, projectEdit, projectEdit, new() { ["Rating"] = "5", ["RowVersion"] = Version(projectReview) });
        check(editedProject.StatusCode == HttpStatusCode.Redirect && (await Record(projectReview.ReviewId)).Rating == 5,
            "Project rating edits use the existing submission flow with optional feedback");
        var ratedDirectory = await Get(other, directoryPath + "?search=Test%20Freelancer");
        check(ratedDirectory.Contains($"{(47d / 17):0.0} out of 5") && ratedDirectory.Contains(">17 ratings</span>"),
            "Directory ratings include public service and project ratings for matching freelancers");

        failures.FailReads = true;
        var unavailable = await anonymous.GetAsync(servicePath + "?rating=2");
        failures.FailReads = false;
        var unavailableHtml = await unavailable.Content.ReadAsStringAsync();
        check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable && unavailableHtml.Contains("temporarily unavailable")
            && unavailableHtml.Contains($"href=\"{servicePath}?rating=2\""), "Public review database failures offer a retry that preserves the selected rating");
    }
}
