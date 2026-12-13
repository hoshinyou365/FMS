using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public sealed class NotificationService(DB db)
{
    private const int MaxContentLength = 4000;

    public async Task AddAsync(
        int userId,
        NotificationType type,
        string title,
        string content,
        string eventKey,
        int? projectId = null,
        int? orderId = null)
    {
        if (await db.Notifications.AnyAsync(notification => notification.EventKey == eventKey))
        {
            return;
        }

        db.Notifications.Add(new Notification
        {
            UserId = userId,
            NotificationType = type,
            Title = title,
            Content = FitContent(content),
            EventKey = eventKey,
            RelatedProjectId = projectId,
            RelatedOrderId = orderId
        });
    }

    public async Task NotifyPaymentStatusAsync(int paymentId)
    {
        var payment = await db.Payments
            .AsNoTracking()
            .Include(item => item.Order)
                .ThenInclude(order => order.OrderItems)
                    .ThenInclude(orderItem => orderItem.Service)
                        .ThenInclude(service => service.FreelancerProfile)
                            .ThenInclude(profile => profile.User)
            .SingleOrDefaultAsync(item => item.PaymentId == paymentId)
            ?? throw new KeyNotFoundException($"Payment {paymentId} was not found.");

        if (payment.PaymentStatus == PaymentStatus.Refunded)
        {
            return;
        }

        var projectNames = string.Join(", ", payment.Order.OrderItems
            .Select(item => item.Service.ServiceTitle)
            .Distinct());
        var freelancerNames = string.Join(", ", payment.Order.OrderItems
            .Select(item => item.Service.FreelancerProfile.User.FullName)
            .Distinct());
        var status = payment.PaymentStatus.ToString();
        var content = $"Payment for “{projectNames}” with {freelancerNames} is {status.ToLowerInvariant()}: RM {payment.Amount:N2}.";
        var recipients = payment.PaymentStatus == PaymentStatus.Successful
            ? payment.Order.OrderItems.Select(item => item.Service.FreelancerId)
                .Append(payment.Order.CustomerId)
                .Distinct()
                .ToArray()
            : [payment.Order.CustomerId];

        await AddToUsersAsync(
            recipients,
            NotificationType.Payment,
            payment.PaymentStatus == PaymentStatus.Successful ? "Payment confirmed" : "Payment update",
            content,
            $"payment:{payment.PaymentStatus.ToString().ToLowerInvariant()}:{payment.PaymentId}",
            orderId: payment.OrderId);
    }

    public async Task NotifyProjectPaymentStatusAsync(int projectPaymentId)
    {
        var payment = await db.ProjectPayments
            .AsNoTracking()
            .Include(item => item.JobRequest)
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == projectPaymentId)
            ?? throw new KeyNotFoundException($"Project payment {projectPaymentId} was not found.");

        var milestoneTitle = payment.ProjectMilestoneId.HasValue
            ? await db.ProjectMilestones
                .Where(milestone => milestone.ProjectMilestoneId == payment.ProjectMilestoneId.Value)
                .Select(milestone => milestone.Title)
                .SingleAsync()
            : null;
        var workName = milestoneTitle is null
            ? $"project “{payment.JobRequest.Title}”"
            : $"job step “{milestoneTitle}” on “{payment.JobRequest.Title}”";
        var content = payment.PaymentStatus == PaymentStatus.Successful
            ? payment.ProjectMilestoneId is null
                ? $"{payment.PaymentMethod} payment for {workName} was verified: RM {payment.Amount:N2}. The project workspace is unlocked. After the customer approves the completed work, an FMS administrator selects and processes the freelancer payout."
                : $"Payment for {workName} was verified: RM {payment.Amount:N2}."
            : payment.PaymentStatus == PaymentStatus.Failed
                ? $"Payment for {workName} could not be verified: RM {payment.Amount:N2}."
                : $"Payment for {workName} is awaiting verification: RM {payment.Amount:N2}.";
        var recipients = payment.PaymentStatus == PaymentStatus.Successful
            ? new[] { payment.CustomerId, payment.FreelancerId }
            : [payment.CustomerId];
        var title = payment.PaymentStatus switch
        {
            PaymentStatus.Successful => "Project payment verified",
            PaymentStatus.Failed => "Project payment not verified",
            _ => "Project payment awaiting verification"
        };

        await AddToUsersAsync(
            recipients,
            NotificationType.Payment,
            title,
            content,
            $"project-payment:{payment.ProjectPaymentId}:attempt:{payment.AttemptNumber}:{payment.PaymentStatus}",
            projectId: payment.JobRequestId);
    }

    public async Task NotifyMessageReceivedAsync(int messageId)
    {
        var message = await db.Messages
            .AsNoTracking()
            .Include(item => item.Sender)
            .SingleOrDefaultAsync(item => item.MessageId == messageId)
            ?? throw new KeyNotFoundException($"Message {messageId} was not found.");

        const int previewLength = 120;
        var preview = message.MessageContent.Length <= previewLength
            ? message.MessageContent
            : string.Concat(message.MessageContent.AsSpan(0, previewLength - 3), "...");
        await AddAsync(
            message.ReceiverId,
            NotificationType.Message,
            $"New message from {message.Sender.FullName}",
            preview,
            $"message:received:{message.MessageId}");
    }

    public Task AddToUsersAsync(
        IEnumerable<int> userIds,
        NotificationType type,
        string title,
        string content,
        string eventKey,
        int? projectId = null,
        int? orderId = null)
    {
        return AddToUsersCoreAsync(userIds, type, title, content, eventKey, projectId, orderId);
    }

    private async Task AddToUsersCoreAsync(
        IEnumerable<int> userIds,
        NotificationType type,
        string title,
        string content,
        string eventKey,
        int? projectId,
        int? orderId)
    {
        var users = userIds.Distinct().ToArray();
        foreach (var batch in users.Chunk(500))
        {
            var eventKeys = batch.Select(userId => $"{eventKey}:user:{userId}").ToArray();
            var existingKeys = await db.Notifications
                .Where(notification => eventKeys.Contains(notification.EventKey))
                .Select(notification => notification.EventKey)
                .ToHashSetAsync();

            foreach (var userId in batch)
            {
                var userEventKey = $"{eventKey}:user:{userId}";
                if (!existingKeys.Contains(userEventKey))
                {
                    db.Notifications.Add(new Notification
                    {
                        UserId = userId,
                        NotificationType = type,
                        Title = title,
                        Content = FitContent(content),
                        EventKey = userEventKey,
                        RelatedProjectId = projectId,
                        RelatedOrderId = orderId
                    });
                }
            }
        }
    }

    private static string FitContent(string content) =>
        content.Length <= MaxContentLength ? content : string.Concat(content.AsSpan(0, MaxContentLength - 3), "...");
}
