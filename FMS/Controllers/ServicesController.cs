
using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

public sealed class ServicesController(DB db, IWebHostEnvironment environment) : Controller
{
    private const int MaxImages = 5;
    private const long MaxImageSize = 5 * 1024 * 1024;
    private const long MaxVideoSize = 25 * 1024 * 1024;
    private const string UploadFolder = "uploads/services";

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Index(string? q, int? categoryId, string? sort,
        decimal? minPrice, decimal? maxPrice, int? maxDeliveryDays, double? minRating)
    {
        var search = q?.Trim();
        var selectedSort = sort is "price-low" or "price-high" or "rating" or "delivery" ? sort : "newest";
        var services = db.Services.AsNoTracking()
            .Where(service => service.ServiceStatus == ServiceStatus.Active)
            .Include(service => service.Category).Include(service => service.Images)
            .Include(service => service.Packages)
            .Include(service => service.ServiceTags).ThenInclude(link => link.Tag)
            .Include(service => service.FreelancerProfile).ThenInclude(profile => profile.User)
            .AsSplitQuery()
            .AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
            services = services.Where(service => service.ServiceTitle.Contains(search)
                || service.Description.Contains(search) || service.Category.CategoryName.Contains(search)
                || (service.Subcategory != null && service.Subcategory.Contains(search))
                || service.FreelancerProfile.User.FullName.Contains(search)
                || service.ServiceTags.Any(link => link.Tag.TagName.Contains(search)));
        if (categoryId.HasValue) services = services.Where(service => service.CategoryId == categoryId.Value);
        if (minPrice.HasValue) services = services.Where(service => service.Price >= minPrice.Value);
        if (maxPrice.HasValue) services = services.Where(service => service.Price <= maxPrice.Value);
        if (maxDeliveryDays.HasValue) services = services.Where(service => service.DeliveryDays <= maxDeliveryDays.Value);
        if (minRating.HasValue) services = services.Where(service => service.FreelancerProfile.Rating >= (decimal)minRating.Value);
        services = selectedSort switch
        {
            "price-low" => services.OrderBy(service => service.Price).ThenBy(service => service.ServiceTitle),
            "price-high" => services.OrderByDescending(service => service.Price).ThenBy(service => service.ServiceTitle),
            "rating" => services.OrderByDescending(service => service.FreelancerProfile.Rating).ThenBy(service => service.ServiceTitle),
            "delivery" => services.OrderBy(service => service.DeliveryDays).ThenBy(service => service.ServiceTitle),
            _ => services.OrderByDescending(service => service.ServiceId)
        };
        return View(new ServiceCatalogViewModel
        {
            Search = search, CategoryId = categoryId, Sort = selectedSort,
            MinPrice = minPrice, MaxPrice = maxPrice, MaxDeliveryDays = maxDeliveryDays, MinRating = minRating,
            Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync(),
            Services = await services.ToListAsync()
        });
    }

    [AllowAnonymous]
    [HttpGet]
    [TypeFilter(typeof(ReviewErrorFilter))]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
    {
        var service = await db.Services
            .AsNoTracking()
            .Include(item => item.Category)
            .Include(item => item.Images)
            .Include(item => item.Packages)
            .Include(item => item.ServiceTags).ThenInclude(link => link.Tag)
            .Include(item => item.FreelancerProfile)
                .ThenInclude(profile => profile.User)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.ServiceId == id);

        if (service is null)
        {
            return NotFound();
        }

        var isOwner = TryGetUserId(out var userId)
            && User.IsInRole(nameof(UserRole.Freelancer))
            && service.FreelancerId == userId;

        if (service.ServiceStatus != ServiceStatus.Active && !isOwner)
        {
            return NotFound();
        }

        var reviews = await ReviewQueries.PageAsync(
            ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem!.ServiceId == id),
            filter, $"/Services/Details/{id}");
        if (User.IsInRole(nameof(UserRole.Customer)) && TryGetUserId(out userId))
            await ReviewQueries.SetCustomerActionsAsync(db, reviews, userId, service.FreelancerId, id);

        return View(new ServiceDetailsViewModel
        {
            Service = service,
            IsOwner = isOwner,
            Reviews = reviews
        });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public async Task<IActionResult> MyServices()
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var services = await db.Services
            .AsNoTracking()
            .Where(service => service.FreelancerId == userId)
            .Include(service => service.Category)
            .Include(service => service.Images)
            .Include(service => service.Packages)
            .Include(service => service.ServiceTags).ThenInclude(link => link.Tag)
            .AsSplitQuery()
            .OrderByDescending(service => service.ServiceId)
            .ToListAsync();

        return View(services);
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        return View("Form", await BuildFormPageAsync(
            new ServiceFormModel(), false));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(130 * 1024 * 1024)]
    public async Task<IActionResult> Create(ServiceFormModel form)
    {
        form ??= new ServiceFormModel();
        form.Basic ??= new ServicePackageFormModel { Title = "Basic" };
        form.Standard ??= new ServicePackageFormModel { Title = "Standard" };
        form.Premium ??= new ServicePackageFormModel { Title = "Premium" };
        form.Images ??= [];
        form.RemoveImageIds ??= [];
        ValidateServiceDetails(form);
        if (!await db.Categories.AnyAsync(category => category.CategoryId == form.CategoryId))
            ModelState.AddModelError(nameof(form.CategoryId), "Choose a valid category.");
        ValidatePackage(form.Basic, "Basic", "Basic"); ValidatePackage(form.Standard, "Standard", "Standard"); ValidatePackage(form.Premium, "Premium", "Premium");
        var uploads = GetSelectedUploads(form); await ValidateUploadsAsync(uploads);
        if (uploads.Count > MaxImages) ModelState.AddModelError(nameof(form.Images), "You can upload a maximum of 5 gallery files (images or videos).");
        if (!ModelState.IsValid) return View("Form", await BuildFormPageAsync(form, false));
        if (!TryGetUserId(out var userId)) return Forbid();
        var profile = await db.FreelancerProfiles.FindAsync(userId);
        if (profile is null) { profile = new FreelancerProfile { FreelancerId = userId }; db.FreelancerProfiles.Add(profile); }
        var service = new Service { FreelancerId = userId, CategoryId = form.CategoryId,
            ServiceTitle = form.ServiceTitle.Trim(), Description = form.Description.Trim(),
            Subcategory = CleanText(form.Subcategory, 120), Price = form.Basic.Price,
            DeliveryDays = form.Basic.DeliveryDays, ServiceStatus = ServiceStatus.Active };
        service.Packages.Add(ToPackage(form.Basic, ServicePackageTier.Basic));
        service.Packages.Add(ToPackage(form.Standard, ServicePackageTier.Standard));
        service.Packages.Add(ToPackage(form.Premium, ServicePackageTier.Premium));
        db.Services.Add(service); await ApplyTagsAsync(service, form.SearchTags); await db.SaveChangesAsync();
        var savedPaths = new List<string>();
        try { db.ServiceImages.AddRange(await SaveUploadedImagesAsync(uploads, service.ServiceId, savedPaths)); await db.SaveChangesAsync(); }
        catch { DeleteStoredImages(savedPaths); throw; }
        TempData["ServiceNotice"] = "Your service has been published.";
        return RedirectToAction(nameof(MyServices));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var service = await db.Services
            .AsNoTracking()
            .Include(item => item.Images)
            .Include(item => item.Packages)
            .Include(item => item.ServiceTags).ThenInclude(link => link.Tag)
            .AsSplitQuery()
            .SingleOrDefaultAsync(
                item => item.ServiceId == id && item.FreelancerId == userId);

        if (service is null)
        {
            return NotFound();
        }

        var form = new ServiceFormModel
        {
            ServiceId = service.ServiceId,
            ServiceTitle = service.ServiceTitle,
            Description = service.Description,
            CategoryId = service.CategoryId,
            Price = service.Price,
            DeliveryDays = service.DeliveryDays,
            Subcategory = service.Subcategory,
            SearchTags = string.Join(", ", service.ServiceTags.Select(link => link.Tag.TagName)),
            Basic = FromPackage(service, ServicePackageTier.Basic),
            Standard = FromPackage(service, ServicePackageTier.Standard),
            Premium = FromPackage(service, ServicePackageTier.Premium)
        };

        return View("Form", await BuildFormPageAsync(form, true));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(130 * 1024 * 1024)]
    public async Task<IActionResult> Edit(ServiceFormModel form)
    {
        form ??= new ServiceFormModel();
        form.Basic ??= new ServicePackageFormModel { Title = "Basic" };
        form.Standard ??= new ServicePackageFormModel { Title = "Standard" };
        form.Premium ??= new ServicePackageFormModel { Title = "Premium" };
        form.Images ??= [];
        form.RemoveImageIds ??= [];
        ValidateServiceDetails(form);
        if (!TryGetUserId(out var userId)) return Forbid();
        var service = await db.Services.Include(item => item.Images).Include(item => item.Packages)
            .Include(item => item.ServiceTags).ThenInclude(link => link.Tag)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.ServiceId == form.ServiceId && item.FreelancerId == userId);
        if (service is null) return NotFound();
        if (!await db.Categories.AnyAsync(category => category.CategoryId == form.CategoryId))
            ModelState.AddModelError(nameof(form.CategoryId), "Choose a valid category.");
        ValidatePackage(form.Basic, "Basic", "Basic"); ValidatePackage(form.Standard, "Standard", "Standard"); ValidatePackage(form.Premium, "Premium", "Premium");
        var imagesToRemove = service.Images.Where(image => form.RemoveImageIds.Contains(image.ServiceImageId)).ToList();
        if (form.RemoveImageIds.Except(service.Images.Select(image => image.ServiceImageId)).Any())
            ModelState.AddModelError(nameof(form.RemoveImageIds), "Invalid image selection.");
        var uploads = GetSelectedUploads(form); await ValidateUploadsAsync(uploads);
        var remainingCount = service.Images.Count - imagesToRemove.Count;
        if (remainingCount + uploads.Count > MaxImages) ModelState.AddModelError(nameof(form.Images), $"You can only keep a maximum of {MaxImages} images per service.");
        if (!ModelState.IsValid) return View("Form", await BuildFormPageAsync(form, true));
        service.CategoryId = form.CategoryId; service.ServiceTitle = form.ServiceTitle.Trim();
        service.Description = form.Description.Trim(); service.Subcategory = CleanText(form.Subcategory, 120);
        service.Price = form.Basic.Price; service.DeliveryDays = form.Basic.DeliveryDays;
        UpsertPackage(service, form.Basic, ServicePackageTier.Basic);
        UpsertPackage(service, form.Standard, ServicePackageTier.Standard);
        UpsertPackage(service, form.Premium, ServicePackageTier.Premium);
        await ApplyTagsAsync(service, form.SearchTags);
        var savedPaths = new List<string>(); var oldPaths = imagesToRemove.Select(image => image.ImagePath).ToList();
        try
        {
            db.ServiceImages.AddRange(await SaveUploadedImagesAsync(uploads, service.ServiceId, savedPaths, remainingCount));
            db.ServiceImages.RemoveRange(imagesToRemove); await db.SaveChangesAsync();
        }
        catch { DeleteStoredImages(savedPaths); throw; }
        DeleteStoredImages(oldPaths); TempData["ServiceNotice"] = "Your service details were updated.";
        return RedirectToAction(nameof(MyServices));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int id, ServiceStatus status)
    {
        if (status is not (ServiceStatus.Active or ServiceStatus.Inactive))
        {
            return BadRequest();
        }

        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var service = await db.Services
            .SingleOrDefaultAsync(
                item => item.ServiceId == id && item.FreelancerId == userId);

        if (service is null)
        {
            return NotFound();
        }

        service.ServiceStatus = status;
        await db.SaveChangesAsync();

        return RedirectToAction(nameof(MyServices));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        var service = await db.Services.Include(item => item.Images).Include(item => item.Packages)
            .Include(item => item.ServiceTags).SingleOrDefaultAsync(item => item.ServiceId == id && item.FreelancerId == userId);
        if (service is null) return NotFound();
        if (await db.OrderItems.AnyAsync(item => item.ServiceId == id))
        {
            service.ServiceStatus = ServiceStatus.Inactive;
            TempData["ServiceNotice"] = "This service has order history, so it was paused instead of deleted.";
        }
        else
        {
            var imagePaths = service.Images.Select(image => image.ImagePath).ToList();
            db.Services.Remove(service); await db.SaveChangesAsync(); DeleteStoredImages(imagePaths);
            TempData["ServiceNotice"] = "Your service was deleted.";
            return RedirectToAction(nameof(MyServices));
        }
        await db.SaveChangesAsync(); return RedirectToAction(nameof(MyServices));
    }

    private void ValidateServiceDetails(ServiceFormModel form)
    {
        if (string.IsNullOrWhiteSpace(form.ServiceTitle))
            ModelState.AddModelError(nameof(form.ServiceTitle), "Enter a service title.");
        else if (form.ServiceTitle.Trim().Length > 200)
            ModelState.AddModelError(nameof(form.ServiceTitle), "The service title cannot exceed 200 characters.");

        if (string.IsNullOrWhiteSpace(form.Description))
            ModelState.AddModelError(nameof(form.Description), "Enter a service description.");
        else if (form.Description.Trim().Length > 5000)
            ModelState.AddModelError(nameof(form.Description), "The description cannot exceed 5,000 characters.");

        if (!string.IsNullOrWhiteSpace(form.Subcategory) && form.Subcategory.Trim().Length > 120)
            ModelState.AddModelError(nameof(form.Subcategory), "The subcategory cannot exceed 120 characters.");

        var tags = (form.SearchTags ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (tags.Length > 12)
            ModelState.AddModelError(nameof(form.SearchTags), "Enter no more than 12 search tags, separated by commas.");
        if (tags.Any(tag => tag.Length > 50))
            ModelState.AddModelError(nameof(form.SearchTags), "Each search tag must be 50 characters or fewer.");
    }

    private void ValidatePackage(ServicePackageFormModel? package, string label, string prefix)
    {
        if (package is null)
        {
            ModelState.AddModelError(prefix, $"The {label} package is required.");
            return;
        }
        if (string.IsNullOrWhiteSpace(package.Title)) ModelState.AddModelError($"{prefix}.Title", $"Enter a name for the {label} package.");
        if (package.Price <= 0 || decimal.Round(package.Price, 2) != package.Price || package.Price > 9999999999999999.99m) ModelState.AddModelError($"{prefix}.Price", $"Enter a valid {label} price greater than RM 0, with no more than 2 decimal places.");
        if (package.DeliveryDays is < 1 or > 3650) ModelState.AddModelError($"{prefix}.DeliveryDays", "Enter a delivery time between 1 and 3650 days.");
        if (string.IsNullOrWhiteSpace(package.Features)) ModelState.AddModelError($"{prefix}.Features", "Add at least one package feature.");
    }
    private static ServicePackage ToPackage(ServicePackageFormModel form, ServicePackageTier tier) => new()
    {
        Tier = tier, Title = string.IsNullOrWhiteSpace(form.Title) ? tier.ToString() : form.Title.Trim(),
        Price = form.Price, DeliveryDays = form.DeliveryDays,
        Features = string.Join("\n", form.Features.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
    };
    private static ServicePackageFormModel FromPackage(Service service, ServicePackageTier tier)
    {
        var package = service.Packages.SingleOrDefault(item => item.Tier == tier);
        if (package is not null) return new() { Title = package.Title, Price = package.Price, DeliveryDays = package.DeliveryDays, Features = package.Features };
        var factor = tier == ServicePackageTier.Basic ? 1m : tier == ServicePackageTier.Standard ? 1.7m : 2.5m;
        return new() { Title = tier.ToString(), Price = Math.Round(service.Price * factor, 2),
            DeliveryDays = Math.Max(1, service.DeliveryDays + (tier == ServicePackageTier.Basic ? 0 : tier == ServicePackageTier.Standard ? 2 : 4)),
            Features = tier == ServicePackageTier.Basic ? "Core service deliverable" : tier == ServicePackageTier.Standard ? "Core service deliverable\nAdditional detail\nExpanded styling options" : "Core service deliverable\nExpanded deliverables\nPriority delivery" };
    }
    private static void UpsertPackage(Service service, ServicePackageFormModel form, ServicePackageTier tier)
    {
        var item = service.Packages.SingleOrDefault(package => package.Tier == tier);
        if (item is null) { service.Packages.Add(ToPackage(form, tier)); return; }
        item.Title = string.IsNullOrWhiteSpace(form.Title) ? tier.ToString() : form.Title.Trim();
        item.Price = form.Price; item.DeliveryDays = form.DeliveryDays;
        item.Features = string.Join("\n", form.Features.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }
    private async Task ApplyTagsAsync(Service service, string? input)
    {
        var names = (input ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(name => name.Length <= 60).Distinct(StringComparer.OrdinalIgnoreCase).Take(12).ToArray();
        db.ServiceTags.RemoveRange(service.ServiceTags); service.ServiceTags.Clear();
        foreach (var name in names)
        {
            var tag = await db.Tags.FirstOrDefaultAsync(item => item.TagName.ToLower() == name.ToLower());
            if (tag is null) { tag = new Tag { TagName = name }; db.Tags.Add(tag); }
            service.ServiceTags.Add(new ServiceTag { Service = service, Tag = tag });
        }
    }
    private static string? CleanText(string? value, int maxLength) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, maxLength)];

    private async Task<ServiceFormPageViewModel> BuildFormPageAsync(
        ServiceFormModel form, bool isEditing)
    {
        var existingImages = isEditing
            ? await db.ServiceImages
                .AsNoTracking()
                .Where(image => image.ServiceId == form.ServiceId)
                .OrderBy(image => image.DisplayOrder)
                .ToListAsync()
            : [];

        return new ServiceFormPageViewModel
        {
            Form = form,
            IsEditing = isEditing,
            ExistingImages = existingImages,
            Categories = await db.Categories
                .AsNoTracking()
                .OrderBy(category => category.CategoryName)
                .ToListAsync()
        };
    }

    private static List<IFormFile> GetSelectedUploads(ServiceFormModel form)
    {
        return form.Images?
            .Where(file => file is not null && file.Length > 0)
            .ToList() ?? [];
    }

    private async Task ValidateUploadsAsync(List<IFormFile> uploads)
    {
        foreach (var file in uploads)
        {
            var extension = await GetGalleryExtensionAsync(file);
            var isVideo = extension == ".mp4";
            var maxSize = isVideo ? MaxVideoSize : MaxImageSize;
            if (file.Length > maxSize)
            {
                ModelState.AddModelError(nameof(ServiceFormModel.Images),
                    $"{file.FileName} exceeds the {(isVideo ? "25 MB" : "5 MB")} file size limit.");
                continue;
            }
            if (extension is null)
            {
                ModelState.AddModelError(nameof(ServiceFormModel.Images),
                    $"{file.FileName} is not a supported JPG, PNG, WEBP or MP4 file.");
            }
        }
    }

    private static async Task<string?> GetGalleryExtensionAsync(IFormFile file)
    {
        if (file.Length < 12)
        {
            return null;
        }

        var header = new byte[12];

        await using var stream = file.OpenReadStream();
        var bytesRead = await stream.ReadAsync(header.AsMemory(0, 12));

        if (bytesRead < 12)
        {
            return null;
        }

        // JPEG
        if (header[0] == 0xFF && header[1] == 0xD8
            && header[2] == 0xFF)
        {
            return ".jpg";
        }

        // PNG
        if (header[0] == 0x89 && header[1] == 0x50
            && header[2] == 0x4E && header[3] == 0x47
            && header[4] == 0x0D && header[5] == 0x0A
            && header[6] == 0x1A && header[7] == 0x0A)
        {
            return ".png";
        }

        // WEBP
        if (header[0] == 0x52 && header[1] == 0x49
            && header[2] == 0x46 && header[3] == 0x46
            && header[8] == 0x57 && header[9] == 0x45
            && header[10] == 0x42 && header[11] == 0x50)
        {
            return ".webp";
        }
        // MP4 files contain the ISO base media file type marker at byte 4.
        if (header[4] == 0x66 && header[5] == 0x74 && header[6] == 0x79 && header[7] == 0x70)
            return ".mp4";

        return null;
    }

    private async Task<List<ServiceImage>> SaveUploadedImagesAsync(
        List<IFormFile> uploads,
        int serviceId,
        List<string> savedPaths,
        int startingOrder = 0)
    {
        var result = new List<ServiceImage>();

        var uploadDirectory = Path.Combine(
            environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"),
            UploadFolder);

        Directory.CreateDirectory(uploadDirectory);

        foreach (var file in uploads)
        {
            var extension = await GetGalleryExtensionAsync(file);

            if (extension is null)
            {
                throw new InvalidOperationException("Invalid image file.");
            }

            var fileName = $"{Guid.NewGuid():N}{extension}";
            var physicalPath = Path.Combine(uploadDirectory, fileName);
            var imagePath = $"/{UploadFolder}/{fileName}";

            await using (var stream = new FileStream(
                physicalPath, FileMode.CreateNew, FileAccess.Write))
            {
                await file.CopyToAsync(stream);
            }

            savedPaths.Add(imagePath);

            result.Add(new ServiceImage
            {
                ServiceId = serviceId,
                ImagePath = imagePath,
                MediaType = extension == ".mp4" ? "video" : "image",
                DisplayOrder = startingOrder + result.Count
            });
        }

        return result;
    }

    private void DeleteStoredImages(IEnumerable<string> imagePaths)
    {
        var uploadDirectory = Path.GetFullPath(Path.Combine(
            environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"),
            UploadFolder));

        foreach (var imagePath in imagePaths)
        {
            var fileName = Path.GetFileName(imagePath);

            if (string.IsNullOrWhiteSpace(fileName)
                || !imagePath.StartsWith(
                    $"/{UploadFolder}/", StringComparison.Ordinal))
            {
                continue;
            }

            var physicalPath = Path.Combine(uploadDirectory, fileName);

            if (System.IO.File.Exists(physicalPath))
            {
                System.IO.File.Delete(physicalPath);
            }
        }
    }

    private bool TryGetUserId(out int userId)
    {
        return int.TryParse(
            User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
