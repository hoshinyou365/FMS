using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class EnquiryFormModel
{
    public Guid CreationKey { get; set; } = Guid.NewGuid();
    [Required(ErrorMessage = "Enter a subject."), StringLength(200, MinimumLength = 5, ErrorMessage = "Use between 5 and 200 characters for the subject.")]
    public string Subject { get; set; } = "";

    [Required(ErrorMessage = "Describe your enquiry."), StringLength(5000, MinimumLength = 10, ErrorMessage = "Use between 10 and 5,000 characters for the description.")]
    public string Description { get; set; } = "";

    [EnumDataType(typeof(EnquiryCategory), ErrorMessage = "Choose a valid category.")]
    public EnquiryCategory Category { get; set; } = EnquiryCategory.General;

    [EnumDataType(typeof(EnquiryPriority), ErrorMessage = "Choose a valid priority.")]
    public EnquiryPriority Priority { get; set; } = EnquiryPriority.Normal;

    public string RowVersion { get; set; } = "";
}

public sealed class EnquiryReplyForm
{
    [Required(ErrorMessage = "Enter a reply."), StringLength(5000, ErrorMessage = "Keep your reply within 5,000 characters.")]
    public string Content { get; set; } = "";

    [Required]
    public string RowVersion { get; set; } = "";
}

public sealed class EnquiryStatusForm
{
    [EnumDataType(typeof(EnquiryStatus), ErrorMessage = "Choose a valid status.")]
    public EnquiryStatus Status { get; set; }

    [Required]
    public string RowVersion { get; set; } = "";
}

public sealed class EnquiryListViewModel
{
    public string? Search { get; set; }
    public EnquiryStatus? Status { get; set; }
    public EnquiryPriority? Priority { get; set; }
    public bool IsAdmin { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public int TotalFiltered { get; set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalFiltered / PageSize));
    public int Total { get; set; }
    public int Open { get; set; }
    public int InProgress { get; set; }
    public int Resolved { get; set; }
    public int Closed { get; set; }
    public IReadOnlyList<CustomerEnquiry> Enquiries { get; set; } = [];
}

public sealed class EnquiryFormPageViewModel
{
    public int? Id { get; set; }
    public EnquiryFormModel Form { get; set; } = new();
    public bool IsEditing => Id.HasValue;
}

public sealed class EnquiryDetailsViewModel
{
    public required CustomerEnquiry Enquiry { get; set; }
    public bool IsAdmin { get; set; }
    public EnquiryReplyForm Reply { get; set; } = new();
}
