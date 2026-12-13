using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class FreelancerMatchingForm : IValidatableObject
{
    [StringLength(4000)] public string? Description { get; set; }
    [StringLength(160)] public string? Headline { get; set; }
    [StringLength(160)] public string? Location { get; set; }
    [StringLength(500), Url] public string? CoverImage { get; set; }
    [StringLength(3000)] public string? Education { get; set; }
    [StringLength(3000)] public string? Certifications { get; set; }
    [StringLength(2000)] public string? Experience { get; set; }
    [StringLength(1000)] public string? Skills { get; set; }
    [Range(typeof(decimal), "0", "9999999999999999")] public decimal? HourlyRate { get; set; }
    public bool Availability { get; set; } = true;
    [EnumDataType(typeof(ExperienceLevel))] public ExperienceLevel? ExperienceLevel { get; set; }
    [StringLength(300)] public string? Languages { get; set; }
    [StringLength(100)] public string? TimeZoneId { get; set; }
    public PrivateFile? ResumeFile { get; set; }
    public IReadOnlyList<FreelancerProfileAttachment> SupportedFiles { get; set; } = [];
    public IReadOnlyList<Portfolio> PortfolioItems { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var skills = (Skills ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (skills.Length > 20 || skills.Any(skill => skill.Length > 100))
            yield return new("Enter at most 20 skills, with no more than 100 characters per skill.", [nameof(Skills)]);
        if (!string.IsNullOrWhiteSpace(TimeZoneId) && !TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out _))
            yield return new("Choose a valid time zone.", [nameof(TimeZoneId)]);
        if (HourlyRate.HasValue && decimal.Round(HourlyRate.Value, 2) != HourlyRate)
            yield return new("Use no more than two decimal places.", [nameof(HourlyRate)]);
    }

}

public sealed class PortfolioFormModel
{
    public int? PortfolioId { get; set; }
    [Required, StringLength(200)]
    public string ProjectTitle { get; set; } = "";
    [StringLength(2000)]
    public string? Description { get; set; }
    [StringLength(2048), Url]
    public string? ProjectUrl { get; set; }
    [StringLength(2048), Url]
    public string? ImageUrl { get; set; }
    public IFormFile? Attachment { get; set; }
}
