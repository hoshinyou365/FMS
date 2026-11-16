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
