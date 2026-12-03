
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace FMS.Models;

public sealed class ServiceFormModel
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

    [Range(0, 100)]
    public int RevisionLimit { get; set; }

    // New: Upload up to 5 service images
    public List<IFormFile> Images { get; set; } = [];

    // New: IDs of existing images selected for removal
    public List<int> RemoveImageIds { get; set; } = [];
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
    public IReadOnlyList<Category> Categories { get; set; } = [];
    public IReadOnlyList<Service> Services { get; set; } = [];
    public IReadOnlySet<int> PromotedServiceIds { get; set; } = new HashSet<int>();
}

public sealed class ServiceDetailsViewModel
{
    public required Service Service { get; set; }
    public bool IsOwner { get; set; }
    public ReviewPage Reviews { get; set; } = new();
}
