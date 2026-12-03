using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public static class ReviewQueries
{
    internal static IQueryable<Order> OrdersReadyForReview(DB db, int customerId) =>
        db.Orders.AsNoTracking().Where(order => order.CustomerId == customerId
            && order.OrderStatus == OrderStatus.Completed
            && !db.Reviews.Any(review => review.OrderId == order.OrderId));

    internal static IQueryable<JobRequest> ProjectsAwaitingReview(DB db, int userId, bool isFreelancer = false) =>
        db.JobRequests.AsNoTracking().Where(job => (isFreelancer ? job.HiredFreelancerId == userId : job.CustomerId == userId)
            && job.Status == JobRequestStatus.Closed
            && !db.Reviews.Any(review => review.JobRequestId == job.JobRequestId && review.AuthorUserId == userId));

    public static async Task SetCustomerActionsAsync(DB db, ReviewPage page, int customerId, int freelancerId, int? serviceId = null)
    {
        if (customerId == freelancerId) return;

        var ownReviews = await db.Reviews.AsNoTracking()
            .Where(review => review.AuthorUserId == customerId && review.CustomerId == customerId
                && ((review.OrderItem != null && review.Order!.OrderStatus == OrderStatus.Completed
                    && (serviceId.HasValue ? review.OrderItem.ServiceId == serviceId : review.OrderItem.Service.FreelancerId == freelancerId))
                    || (!serviceId.HasValue && review.JobRequest != null && review.JobRequest.HiredFreelancerId == freelancerId
                        && review.JobRequest.Status == JobRequestStatus.Closed)))
            .OrderByDescending(review => review.ReviewDate).ThenByDescending(review => review.ReviewId)
            .Select(review => new OwnReviewRating(review.ReviewId, review.Rating, review.IsHidden, review.JobRequestId))
            .ToListAsync();
        foreach (var review in ownReviews)
        {
            if (review.JobRequestId is int jobId && !await ProjectCompletion.IsCompleteAsync(db, jobId)) continue;
            page.OwnReview = review;
            break;
        }

        var orderItemId = await OrdersReadyForReview(db, customerId).SelectMany(order => order.OrderItems)
            .Where(item => serviceId.HasValue ? item.ServiceId == serviceId : item.Service.FreelancerId == freelancerId)
            .OrderByDescending(item => item.OrderId).ThenBy(item => item.OrderItemId)
            .Select(item => (int?)item.OrderItemId).FirstOrDefaultAsync();
        if (orderItemId.HasValue)
        {
            page.WriteReviewUrl = $"/Reviews/Create?orderItemId={orderItemId}";
            return;
        }

        if (serviceId.HasValue) return;

        var projectIds = await ProjectsAwaitingReview(db, customerId)
            .Where(job => job.HiredFreelancerId == freelancerId)
            .OrderByDescending(job => job.ProjectApprovedAtUtc).ThenByDescending(job => job.JobRequestId)
            .Select(job => job.JobRequestId).ToListAsync();
        foreach (var jobId in projectIds)
        {
            if (!await ProjectCompletion.IsCompleteAsync(db, jobId)) continue;
            page.WriteReviewUrl = $"/Reviews/CreateProject?jobRequestId={jobId}";
            break;
        }
    }

    public static IQueryable<Review> Public(IQueryable<Review> reviews) => reviews.Where(review => !review.IsHidden
        && review.DeletedAtUtc == null
        && ((review.OrderItem != null
                && review.OrderItem.Service.ServiceStatus == ServiceStatus.Active
                && review.OrderItem.Service.FreelancerProfile.User.Role == UserRole.Freelancer
                && review.OrderItem.Service.FreelancerProfile.User.AccountStatus == AccountStatus.Active)
            || (review.JobRequest != null
                && review.JobRequest.Status == JobRequestStatus.Closed
                && review.JobRequest.HiredFreelancer != null
                && review.AuthorUserId == review.CustomerId
                && review.JobRequest.HiredFreelancer.User.Role == UserRole.Freelancer
                && review.JobRequest.HiredFreelancer.User.AccountStatus == AccountStatus.Active)));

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
                || review.Author.FullName.Contains(search)
                || (review.OrderItem != null && review.OrderItem.Service.ServiceTitle.Contains(search))
                || (review.JobRequest != null && review.JobRequest.Title.Contains(search)));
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
            Reviews = await ordered.AsNoTracking().Include(review => review.Author)
                .Include(review => review.CustomerProfile).ThenInclude(profile => profile.User)
                .Include(review => review.OrderItem).ThenInclude(item => item!.Service)
                    .ThenInclude(service => service.FreelancerProfile).ThenInclude(profile => profile.User)
                .Include(review => review.JobRequest).ThenInclude(job => job!.HiredFreelancer).ThenInclude(profile => profile!.User)
                .Skip((filter.Page - 1) * 10).Take(10).ToListAsync()
        };
    }
}
