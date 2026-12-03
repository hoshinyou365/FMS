using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class CustomerEnquiry
{
    public Guid? CreationKey { get; set; }
    public int CustomerEnquiryId { get; set; }
    public int CustomerId { get; set; }
    public required string Subject { get; set; }
    public required string Description { get; set; }
    public EnquiryCategory Category { get; set; } = EnquiryCategory.General;
    public EnquiryPriority Priority { get; set; } = EnquiryPriority.Normal;
    public EnquiryStatus Status { get; set; } = EnquiryStatus.Open;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public User Customer { get; set; } = null!;
    public ICollection<EnquiryReply> Replies { get; set; } = new List<EnquiryReply>();
    public string Reference => $"ENQ-{CustomerEnquiryId:D5}";
    public bool CanEdit => Status == EnquiryStatus.Open && Replies.Count == 0;
}

public sealed class EnquiryReply
{
    public int EnquiryReplyId { get; set; }
    public int CustomerEnquiryId { get; set; }
    public int AuthorId { get; set; }
    public required string Content { get; set; }
    public bool IsStaffReply { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public CustomerEnquiry Enquiry { get; set; } = null!;
    public User Author { get; set; } = null!;
}

public enum EnquiryStatus
{
    Open = 1,
    [Display(Name = "In progress")] InProgress = 2,
    Resolved = 3,
    Closed = 4
}

public enum EnquiryCategory
{
    General = 1,
    Account = 2,
    [Display(Name = "Services & projects")] Services = 3,
    [Display(Name = "Billing & payments")] Billing = 4,
    [Display(Name = "Technical issue")] Technical = 5
}

public enum EnquiryPriority
{
    Low = 1,
    Normal = 2,
    High = 3
}

public static class EnquiryLabels
{
    public static string Label(this EnquiryStatus status) => status == EnquiryStatus.InProgress ? "In progress" : status.ToString();
    public static string Label(this EnquiryCategory category) => category switch
    {
        EnquiryCategory.Services => "Services & projects",
        EnquiryCategory.Billing => "Billing & payments",
        EnquiryCategory.Technical => "Technical issue",
        _ => category.ToString()
    };
}
