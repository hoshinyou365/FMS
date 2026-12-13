using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class MarketingContentForm : IValidatableObject
{
    [Required, StringLength(120, MinimumLength = 3)]
    [Display(Name = "What are you promoting?")]
    public string Topic { get; set; } = "";

    [Required, StringLength(2000, MinimumLength = 10)]
    [Display(Name = "Describe your service or offer")]
    public string Description { get; set; } = "";

    [Required]
    public string Platform { get; set; } = "Facebook";

    [Required]
    public string Tone { get; set; } = "Professional and friendly";

    [Required]
    public string Goal { get; set; } = "Attract potential clients";

    [StringLength(120)]
    [Display(Name = "Call to action (optional)")]
    public string? CallToAction { get; set; }

    public string? GeneratedContent { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var allowedPlatforms = new[] { "Facebook", "Instagram", "LinkedIn", "TikTok", "X" };
        var allowedTones = new[] { "Professional and friendly", "Creative and engaging", "Formal", "Casual" };
        var allowedGoals = new[] { "Attract potential clients", "Promote a service", "Announce an offer", "Build brand awareness" };
        if (!allowedPlatforms.Contains(Platform, StringComparer.Ordinal))
            yield return new("Choose a supported social media platform.", [nameof(Platform)]);
        if (!allowedTones.Contains(Tone, StringComparer.Ordinal))
            yield return new("Choose a supported writing tone.", [nameof(Tone)]);
        if (!allowedGoals.Contains(Goal, StringComparer.Ordinal))
            yield return new("Choose a supported marketing goal.", [nameof(Goal)]);
    }
}
