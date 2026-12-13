using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public sealed class NotificationReminderService(
    IServiceScopeFactory scopeFactory,
    ILogger<NotificationReminderService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            await SendRemindersAsync(stoppingToken);
            await Task.Delay(TimeSpan.FromHours(6), stoppingToken);
        }
    }

    private async Task SendRemindersAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DB>();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
        var now = DateTime.UtcNow;

        var jobs = await db.JobRequests
            .AsNoTracking()
            .Include(job => job.CustomerProfile)
                .ThenInclude(profile => profile.User)
            .Where(job => job.Status != JobRequestStatus.Cancelled
                && job.DeadlineUtc.HasValue
                && job.DeadlineUtc.Value <= now.AddDays(1))
            .ToListAsync(cancellationToken);

        foreach (var job in jobs)
        {
            var isOverdue = job.DeadlineUtc!.Value < now;
            var kind = isOverdue ? "overdue" : "approaching";
            var cadence = isOverdue ? now.ToString("yyyyMMdd") : job.DeadlineUtc.Value.Date.ToString("yyyyMMdd");
            var title = isOverdue ? "Project deadline overdue" : "Project deadline approaching";
            var message = isOverdue
                ? $"“{job.Title}” passed its deadline on {job.DeadlineUtc.Value.ToLocalTime():MMM d, yyyy}."
                : $"“{job.Title}” is due by {job.DeadlineUtc.Value.ToLocalTime():MMM d, yyyy}.";
            var recipients = job.HiredFreelancerId.HasValue
                ? new[] { job.CustomerId, job.HiredFreelancerId.Value }
                : [job.CustomerId];

            await notifications.AddToUsersAsync(
                recipients,
                NotificationType.Deadline,
                title,
                message,
                $"job-deadline:{kind}:{job.JobRequestId}:{cadence}",
                projectId: job.JobRequestId);
        }

        var jobDetails = await db.JobDetails
            .AsNoTracking()
            .Include(details => details.JobRequest)
            .Where(details => details.JobRequest.Status != JobRequestStatus.Cancelled
                && details.DeadlineUtc.HasValue
                && details.DeadlineUtc.Value <= now.AddDays(1))
            .ToListAsync(cancellationToken);

        foreach (var details in jobDetails)
        {
            if (details.JobRequest.DeadlineUtc?.Date == details.DeadlineUtc!.Value.Date)
                continue;

            var isOverdue = details.DeadlineUtc!.Value < now;
            var kind = isOverdue ? "overdue" : "approaching";
            var cadence = isOverdue ? now.ToString("yyyyMMdd") : details.DeadlineUtc.Value.Date.ToString("yyyyMMdd");
            var title = isOverdue ? "Project deadline overdue" : "Project deadline approaching";
            var message = isOverdue
                ? $"“{details.JobTitle}” for “{details.JobRequest.Title}” passed its deadline on {details.DeadlineUtc.Value.ToLocalTime():MMM d, yyyy}."
                : $"“{details.JobTitle}” for “{details.JobRequest.Title}” is due by {details.DeadlineUtc.Value.ToLocalTime():MMM d, yyyy}.";
            var recipients = details.JobRequest.HiredFreelancerId.HasValue
                ? new[] { details.JobRequest.CustomerId, details.JobRequest.HiredFreelancerId.Value }
                : [details.JobRequest.CustomerId];

            await notifications.AddToUsersAsync(
                recipients,
                NotificationType.Deadline,
                title,
                message,
                $"job-details-deadline:{kind}:{details.JobDetailsId}:{cadence}",
                projectId: details.JobRequestId);
        }

        var unpaidOrders = await db.Orders
            .AsNoTracking()
            .Where(order => order.OrderStatus == OrderStatus.Pending
                && !order.Payments.Any(payment => payment.PaymentStatus == PaymentStatus.Successful))
            .Include(order => order.Payments)
            .Include(order => order.OrderItems)
                .ThenInclude(item => item.Service)
                    .ThenInclude(service => service.FreelancerProfile)
                        .ThenInclude(profile => profile.User)
            .ToListAsync(cancellationToken);

        foreach (var order in unpaidOrders)
        {
            var latestPaymentStatus = order.Payments
                .OrderByDescending(payment => payment.PaymentDate)
                .Select(payment => payment.PaymentStatus)
                .FirstOrDefault();
            var statusText = order.Payments.Count == 0 ? "Pending" : latestPaymentStatus.ToString();
            var projectName = string.Join(", ", order.OrderItems.Select(item => item.Service.ServiceTitle).Distinct());
            var freelancerNames = string.Join(", ", order.OrderItems
                .Select(item => item.Service.FreelancerProfile.User.FullName)
                .Distinct());
            var content = $"Payment for “{projectName}” with {freelancerNames} is {statusText.ToLowerInvariant()}: RM {order.TotalAmount:N2}.";

            await notifications.AddAsync(
                order.CustomerId,
                NotificationType.Payment,
                "Outstanding payment",
                content,
                $"payment-reminder:order:{order.OrderId}:{now:yyyyMMdd}",
                orderId: order.OrderId);
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Processed marketplace notification reminders at {ProcessedAtUtc}.", now);
    }
}
