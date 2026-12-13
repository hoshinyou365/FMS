
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace FMS.Models;

public sealed class ServiceFormModel : IValidatableObject
{
    public int ServiceId { get; set; }

    [Required, StringLength(200)]
    public string ServiceTitle { get; set; } = "";

    [Required, StringLength(5000)]
    public string Description { get; set; } = "";

    [Range(1, int.MaxValue)]
    public int CategoryId { get; set; }

    [Range(typeof(decimal), "0", "9999999999999999")]
    public decimal Price { get; set; }

    [Range(1, 3650)]
    public int DeliveryDays { get; set; } = 7;

    [StringLength(120)]
    public string? Subcategory { get; set; }

    [StringLength(500)]
    public string? SearchTags { get; set; }

    [Required]
    public ServicePackageFormModel Basic { get; set; } = new() { Title = "Basic" };
    [Required]
    public ServicePackageFormModel Standard { get; set; } = new() { Title = "Standard" };
    [Required]
    public ServicePackageFormModel Premium { get; set; } = new() { Title = "Premium" };

    // New: Upload up to 5 service images
    public List<IFormFile> Images { get; set; } = [];

    // New: IDs of existing images selected for removal
    public List<int> RemoveImageIds { get; set; } = [];

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Images is null || Images.Count(file => file is not null && file.Length > 0) > 5)
            yield return new("Upload no more than five gallery files.", [nameof(Images)]);
        if (Basic is null || Standard is null || Premium is null)
            yield return new("All three service packages (Basic, Standard and Premium) are required.", [nameof(Basic)]);
        if (SearchTags?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Length > 12)
            yield return new("Enter no more than 12 search tags, separated by commas.", [nameof(SearchTags)]);
        if (RemoveImageIds is null || RemoveImageIds.Any(id => id <= 0))
            yield return new("The selected image removal list is invalid.", [nameof(RemoveImageIds)]);
    }
}

public sealed class ServicePackageFormModel
{
    [Required, StringLength(100)] public string Title { get; set; } = "";
    [Range(typeof(decimal), "0.01", "9999999999999999")] public decimal Price { get; set; }
    [Range(1, 3650)] public int DeliveryDays { get; set; } = 7;
    [Required, StringLength(3000)] public string Features { get; set; } = "";
}

public sealed class ServiceFormPageViewModel
{
    public ServiceFormModel Form { get; set; } = new();
    public IReadOnlyList<Category> Categories { get; set; } = [];
    public bool IsEditing { get; set; }

    // New: Display images already uploaded
    public IReadOnlyList<ServiceImage> ExistingImages { get; set; } = [];
}

public sealed class ServiceCatalogViewModel
{
    public string? Search { get; set; }
    public int? CategoryId { get; set; }
    public string Sort { get; set; } = "newest";
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    public int? MaxDeliveryDays { get; set; }
    public double? MinRating { get; set; }
    public IReadOnlyList<Category> Categories { get; set; } = [];
    public IReadOnlyList<Service> Services { get; set; } = [];
}

public sealed class ServiceDetailsViewModel
{
    public required Service Service { get; set; }
    public bool IsOwner { get; set; }
    public int? SelectedPackageId { get; set; }
    public ReviewPage Reviews { get; set; } = new();
}
