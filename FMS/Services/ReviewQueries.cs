using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public static class ReviewQueries
{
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
                .Include(review => review.JobRequest).ThenInclude(job => job!.HiredFreelancer).ThenInclude(profile => profile!.User)
                .Skip((filter.Page - 1) * 10).Take(10).ToListAsync()
        };
    }
}
