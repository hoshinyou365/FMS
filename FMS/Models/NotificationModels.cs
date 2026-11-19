namespace FMS.Models;

public sealed class NotificationListViewModel
{
    public IReadOnlyList<Notification> Notifications { get; init; } = [];
    public NotificationType? SelectedType { get; init; }
    public int UnreadCount { get; init; }
}

public sealed class NotificationBellViewModel
{
    public IReadOnlyList<Notification> Notifications { get; init; } = [];
    public int UnreadCount { get; init; }
}
