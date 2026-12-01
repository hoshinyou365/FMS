using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class JobDetailsFormModel
{
    public int JobRequestId { get; set; }

    [Required, StringLength(200)]
    public string JobTitle { get; set; } = "";

    [Required, StringLength(4000)]
    public string Description { get; set; } = "";

    [Required, StringLength(4000)]
    public string Requirements { get; set; } = "";

    [Required, StringLength(4000)]
    public string Deliverables { get; set; } = "";

    [DataType(DataType.Date)]
    public DateTime? DeadlineUtc { get; set; }

    public List<IFormFile> ReferenceFiles { get; set; } = [];
    public List<int> RemoveReferenceIds { get; set; } = [];
}

public sealed class ProgressUpdateFormModel
{
    public int JobDetailsId { get; set; }
    public int? ProgressUpdateId { get; set; }

    [Range(0, 100)]
    public int ProgressPercentage { get; set; }

    [Required, StringLength(4000)]
    public string Description { get; set; } = "";

    public IFormFile? ProofFile { get; set; }
    public bool Submit { get; set; }
}

