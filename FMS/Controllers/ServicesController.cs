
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
    private const string UploadFolder = "uploads/services";

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> Index(string? q, int? categoryId, string? sort)
    {
        var search = q?.Trim();
        var selectedSort = sort is "price-low" or "price-high" ? sort : "newest";

        var services = db.Services
            .AsNoTracking()
            .Where(service => service.ServiceStatus == ServiceStatus.Active)
            .Include(service => service.Category)
            .Include(service => service.Images)
            .Include(service => service.FreelancerProfile)
                .ThenInclude(profile => profile.User)
            .AsQueryable();

        if (!string.IsNullOrEmpty(search))
        {
            services = services.Where(service =>
                service.ServiceTitle.Contains(search)
                || service.Description.Contains(search)
                || service.Category.CategoryName.Contains(search)
                || service.FreelancerProfile.User.FullName.Contains(search));
        }

        if (categoryId.HasValue)
        {
            services = services.Where(service => service.CategoryId == categoryId.Value);
        }

        var promotedServiceIds = db.ServicePromotions.AsNoTracking()
            .Where(promotion => promotion.PaymentStatus == PaymentStatus.Successful
                && promotion.StartsAtUtc <= DateTime.UtcNow && promotion.ExpiresAtUtc > DateTime.UtcNow)
            .Select(promotion => promotion.ServiceId);
        services = selectedSort switch
        {
            "price-low" => services.OrderByDescending(service => promotedServiceIds.Contains(service.ServiceId)).ThenBy(service => service.Price).ThenBy(service => service.ServiceTitle),
            "price-high" => services.OrderByDescending(service => promotedServiceIds.Contains(service.ServiceId)).ThenByDescending(service => service.Price).ThenBy(service => service.ServiceTitle),
            _ => services.OrderByDescending(service => promotedServiceIds.Contains(service.ServiceId)).ThenByDescending(service => service.ServiceId)
        };

        return View(new ServiceCatalogViewModel
        {
            Search = search,
            CategoryId = categoryId,
            Sort = selectedSort,
            Categories = await db.Categories.AsNoTracking()
                .OrderBy(category => category.CategoryName).ToListAsync(),
            Services = await services.ToListAsync(),
            PromotedServiceIds = (await promotedServiceIds.ToListAsync()).ToHashSet()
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
            .Include(item => item.FreelancerProfile)
                .ThenInclude(profile => profile.User)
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
    public async Task<IActionResult> Create(ServiceFormModel form)
    {
        if (!await db.Categories.AnyAsync(
            category => category.CategoryId == form.CategoryId))
        {
            ModelState.AddModelError(
                nameof(form.CategoryId), "Choose a valid category.");
        }

        var uploads = GetSelectedUploads(form);
        await ValidateUploadsAsync(uploads);

        if (uploads.Count > MaxImages)
        {
            ModelState.AddModelError(
                nameof(form.Images), "You can upload a maximum of 5 images.");
        }

        if (!ModelState.IsValid)
        {
            return View("Form", await BuildFormPageAsync(form, false));
        }

        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var profile = await db.FreelancerProfiles.FindAsync(userId);

        if (profile is null)
        {
            profile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(profile);
        }

        var service = new Service
        {
            FreelancerId = userId,
            CategoryId = form.CategoryId,
            ServiceTitle = form.ServiceTitle.Trim(),
            Description = form.Description.Trim(),
            Price = form.Price,
            DeliveryDays = form.DeliveryDays,
            RevisionLimit = form.RevisionLimit,
            ServiceStatus = ServiceStatus.Active
        };

        db.Services.Add(service);
        await db.SaveChangesAsync();

        var savedPaths = new List<string>();

        try
        {
            var images = await SaveUploadedImagesAsync(
                uploads, service.ServiceId, savedPaths);

            db.ServiceImages.AddRange(images);
            await db.SaveChangesAsync();
        }
        catch
        {
            DeleteStoredImages(savedPaths);
            throw;
        }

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
            RevisionLimit = service.RevisionLimit
        };

        return View("Form", await BuildFormPageAsync(form, true));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(ServiceFormModel form)
    {
        if (!TryGetUserId(out var userId))
        {
            return Forbid();
        }

        var service = await db.Services
            .Include(item => item.Images)
            .SingleOrDefaultAsync(
                item => item.ServiceId == form.ServiceId
                && item.FreelancerId == userId);

        if (service is null)
        {
            return NotFound();
        }

        if (!await db.Categories.AnyAsync(
            category => category.CategoryId == form.CategoryId))
        {
            ModelState.AddModelError(
                nameof(form.CategoryId), "Choose a valid category.");
        }

        var imagesToRemove = service.Images
            .Where(image => form.RemoveImageIds.Contains(image.ServiceImageId))
            .ToList();

        if (form.RemoveImageIds.Except(
            service.Images.Select(image => image.ServiceImageId)).Any())
        {
            ModelState.AddModelError(
                nameof(form.RemoveImageIds), "Invalid image selection.");
        }

        var uploads = GetSelectedUploads(form);
        await ValidateUploadsAsync(uploads);

        var remainingCount = service.Images.Count - imagesToRemove.Count;

        if (remainingCount + uploads.Count > MaxImages)
        {
            ModelState.AddModelError(
                nameof(form.Images),
                $"You can only keep a maximum of {MaxImages} images per service. Remove an existing image first.");
        }

        if (!ModelState.IsValid)
        {
            return View("Form", await BuildFormPageAsync(form, true));
        }

        service.CategoryId = form.CategoryId;
        service.ServiceTitle = form.ServiceTitle.Trim();
        service.Description = form.Description.Trim();
        service.Price = form.Price;
        service.DeliveryDays = form.DeliveryDays;
        service.RevisionLimit = form.RevisionLimit;

        var savedPaths = new List<string>();
        var oldPaths = imagesToRemove.Select(image => image.ImagePath).ToList();

        try
        {
            var newImages = await SaveUploadedImagesAsync(
                uploads, service.ServiceId, savedPaths,
                remainingCount);

            db.ServiceImages.AddRange(newImages);
            db.ServiceImages.RemoveRange(imagesToRemove);

            await db.SaveChangesAsync();
        }
        catch
        {
            DeleteStoredImages(savedPaths);
            throw;
        }

        DeleteStoredImages(oldPaths);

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
            if (file.Length > MaxImageSize)
            {
                ModelState.AddModelError(
                    nameof(ServiceFormModel.Images),
                    $"{file.FileName} exceeds the 5 MB file size limit.");
                continue;
            }

            var extension = await GetImageExtensionAsync(file);

            if (extension is null)
            {
                ModelState.AddModelError(
                    nameof(ServiceFormModel.Images),
                    $"{file.FileName} is not a valid JPG, PNG or WEBP image.");
            }
        }
    }

    private static async Task<string?> GetImageExtensionAsync(IFormFile file)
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
            var extension = await GetImageExtensionAsync(file);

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
