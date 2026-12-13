using FMS.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FMS.Services;

public sealed class FreelancerRecommendationService(DB db, ISemanticMatcher semantic,
    IOptions<RecommendationOptions> options, TimeProvider clock)
{
    public async Task<IReadOnlyList<FreelancerCandidate>> CandidatesAsync(int jobId, JobRequestFormModel form, CancellationToken token)
    {
        var profiles = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.User.Role == UserRole.Freelancer && profile.User.AccountStatus == AccountStatus.Active)
            .Select(profile => new
            {
                Id = profile.FreelancerId, Name = profile.User.FullName, Summary = profile.Description,
                profile.Experience, profile.ExperienceLevel, profile.HourlyRate, profile.Availability,
                profile.Languages, profile.TimeZoneId,
                Skills = profile.FreelancerSkills.Select(item => item.Skill.SkillName).ToList(),
                Categories = profile.Services.Where(service => service.ServiceStatus == ServiceStatus.Active).Select(service => service.CategoryId).Distinct().ToList(),
                Offers = profile.Services.Where(service => service.ServiceStatus == ServiceStatus.Active
                    && (!form.CategoryId.HasValue || service.CategoryId == form.CategoryId))
                    .OrderBy(service => service.ServiceId)
                    .Select(service => new FreelancerOffer(service.ServiceId, service.ServiceTitle, service.Description, service.Price, service.DeliveryDays)).ToList(),
                Tags = profile.Services.Where(service => service.ServiceStatus == ServiceStatus.Active
                    && (!form.CategoryId.HasValue || service.CategoryId == form.CategoryId))
                    .SelectMany(service => service.ServiceTags.Select(tag => tag.Tag.TagName)).ToList(),
                Portfolio = profile.PortfolioItems.OrderByDescending(item => item.CreatedDate)
                    .Select(item => new PortfolioEvidence(item.ProjectTitle, item.Description)).ToList()
            }).AsSplitQuery().ToListAsync(token);
        var proposals = await db.JobProposals.AsNoTracking().Where(proposal => proposal.JobRequestId == jobId)
            .Select(proposal => new { proposal.FreelancerId, proposal.BidAmount, proposal.EstimatedDays, proposal.CoverLetter })
            .ToDictionaryAsync(proposal => proposal.FreelancerId, token);
        var invitations = await db.Notifications.AsNoTracking().Where(notification => notification.RelatedProjectId == jobId
            && notification.EventKey.StartsWith("recommendation:invite:"))
            .Select(notification => notification.UserId).ToListAsync(token);
        var ratings = await ReviewQueries.Public(db.Reviews)
            .Where(review =>
                (review.OrderItem != null
                    && review.Order!.OrderStatus == OrderStatus.Completed
                    && review.Order.Payments.Any(payment => payment.PaymentStatus == PaymentStatus.Successful))
                || (review.JobRequest != null && review.JobRequest.HiredFreelancerId.HasValue))
            .GroupBy(review => review.OrderItem != null
                ? review.OrderItem.Service.FreelancerId
                : review.JobRequest!.HiredFreelancerId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count(), Average = group.Average(review => (double)review.Rating) })
            .ToDictionaryAsync(item => item.Id, token);
        var completedOrders = await db.OrderItems.Where(item => item.Order.OrderStatus == OrderStatus.Completed)
            .GroupBy(item => item.Service.FreelancerId)
            .Select(group => new { Id = group.Key, Count = group.Select(item => item.OrderId).Distinct().Count() })
            .ToDictionaryAsync(item => item.Id, item => item.Count, token);
        var hiredJobs = db.JobRequests.Where(job => job.HiredFreelancerId.HasValue
            && job.Status == JobRequestStatus.Closed
            && job.ProjectApprovedAtUtc.HasValue);
        var completedMilestoneJobIds = hiredJobs
            .Where(job => job.Milestones.Any(milestone => milestone.Status != MilestoneStatus.Cancelled)
                && job.Milestones.All(milestone => milestone.Status == MilestoneStatus.Approved || milestone.Status == MilestoneStatus.Cancelled)
                && ((job.PaymentPlan == ProjectPaymentPlan.FullProject
                        && job.ProjectPayments.Any(payment => payment.ProjectMilestoneId == null && payment.PaymentStatus == PaymentStatus.Successful))
                    || (job.PaymentPlan == ProjectPaymentPlan.PerMilestone
                        && job.Milestones.Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
                            .All(milestone => job.ProjectPayments.Any(payment =>
                                payment.ProjectMilestoneId == milestone.ProjectMilestoneId
                                && payment.PaymentStatus == PaymentStatus.Successful)))))
            .Select(job => job.JobRequestId);
        var completedProgressJobIds = hiredJobs
            .Where(job => job.ProjectApprovedAtUtc.HasValue
                && db.JobDetails.Any(details => details.JobRequestId == job.JobRequestId
                    && details.ProgressUpdates.Any(update => update.Status == ProgressUpdateStatus.Submitted
                        && update.ProgressPercentage == 100))
                && ((job.PaymentPlan == ProjectPaymentPlan.FullProject
                        && job.ProjectPayments.Any(payment => payment.ProjectMilestoneId == null && payment.PaymentStatus == PaymentStatus.Successful))
                    || (job.PaymentPlan == ProjectPaymentPlan.PerMilestone
                        && job.Milestones.Where(milestone => milestone.Status != MilestoneStatus.Cancelled).Any()
                        && job.Milestones.Where(milestone => milestone.Status != MilestoneStatus.Cancelled)
                            .All(milestone => job.ProjectPayments.Any(payment =>
                                payment.ProjectMilestoneId == milestone.ProjectMilestoneId
                                && payment.PaymentStatus == PaymentStatus.Successful)))))
            .Select(job => job.JobRequestId);
        var completedJobs = await db.JobRequests
            .Where(job => completedMilestoneJobIds.Union(completedProgressJobIds).Contains(job.JobRequestId))
            .GroupBy(job => job.HiredFreelancerId!.Value)
            .Select(group => new { Id = group.Key, Count = group.Count() }).ToDictionaryAsync(item => item.Id, item => item.Count, token);
        return profiles.Select(profile =>
        {
            proposals.TryGetValue(profile.Id, out var proposal);
            ratings.TryGetValue(profile.Id, out var rating);
            return new FreelancerCandidate
            {
                Id = profile.Id, Name = profile.Name, Summary = profile.Summary, Experience = profile.Experience,
                ExperienceLevel = profile.ExperienceLevel, HourlyRate = profile.HourlyRate,
                Available = profile.Availability, Active = true, Languages = profile.Languages, TimeZoneId = profile.TimeZoneId,
                Skills = profile.Skills.Concat(profile.Tags).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                CategoryIds = profile.Categories,
                Offers = proposal is null ? profile.Offers : [new(null, "Proposal for this project", proposal.CoverLetter, proposal.BidAmount, proposal.EstimatedDays)],
                Portfolio = profile.Portfolio, HasProposal = proposal is not null, Invited = invitations.Contains(profile.Id),
                VerifiedRating = rating?.Average, VerifiedReviewCount = rating?.Count ?? 0,
                CompletedProjects = completedOrders.GetValueOrDefault(profile.Id) + completedJobs.GetValueOrDefault(profile.Id)
            };
        }).ToArray();
    }

    public async Task<RecommendationResult> RecommendAsync(int jobId, JobRequestFormModel form, CancellationToken token)
    {
        var candidates = await CandidatesAsync(jobId, form, token);
        var today = clock.GetUtcNow().UtcDateTime.Date;
        var exclusions = new Dictionary<string, int>();
        var eligible = new List<FreelancerCandidate>();
        foreach (var candidate in candidates)
        {
            var reason = RecommendationEngine.Exclusion(form, candidate, today);
            if (reason is null) eligible.Add(candidate);
            else exclusions[reason] = exclusions.GetValueOrDefault(reason) + 1;
        }
        if (candidates.Count == 0)
            return new([], "deterministic",
                "There are no active freelancer profiles to recommend yet. Ask freelancers to activate their accounts and make their profiles available for work.",
                0, exclusions);
        if (eligible.Count == 0)
            return new([], "deterministic",
                "Freelancers were found, but none passed the requirements marked as mandatory. Review the exclusion reasons below, or make the requirements more flexible.",
                0, exclusions);
        var scores = await semantic.MatchAsync(RecommendationEngine.ProjectText(form), eligible.Select(RecommendationEngine.CandidateText).ToArray(), token);
        // A provider must return a complete, finite set. Never mix partial AI scores with lexical scores.
        if (scores is not null && (scores.Length != eligible.Count || scores.Any(score => !double.IsFinite(score) || score < 0 || score > 1))) scores = null;
        var ranked = eligible.Select((candidate, index) => RecommendationEngine.Rank(form, candidate, options.Value.Weights, today, scores?[index]))
            .OrderByDescending(item => item.MatchScore).ThenBy(item => item.FreelancerId).Take(5).ToArray();
        return new(ranked, scores is null ? "deterministic" : "semantic",
            scores is null ? "Using deterministic skill and keyword matching. Semantic matching is unavailable or not configured."
                : "Using AI semantic relevance together with project requirements, professional profile evidence, and verified reviews.", eligible.Count, exclusions);
    }
}
