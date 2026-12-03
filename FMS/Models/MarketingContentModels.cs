using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class MarketingContentForm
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
}
