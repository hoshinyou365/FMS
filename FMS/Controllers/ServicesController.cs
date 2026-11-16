using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

public sealed class ServicesController(DB db) : Controller
{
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

        services = selectedSort switch
        {
            "price-low" => services.OrderBy(service => service.Price).ThenBy(service => service.ServiceTitle),
            "price-high" => services.OrderByDescending(service => service.Price).ThenBy(service => service.ServiceTitle),
            _ => services.OrderByDescending(service => service.ServiceId)
        };

        return View(new ServiceCatalogViewModel
        {
            Search = search,
            CategoryId = categoryId,
            Sort = selectedSort,
            Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync(),
            Services = await services.ToListAsync()
        });
    }

    [AllowAnonymous]
    [HttpGet]
    [TypeFilter(typeof(ReviewErrorFilter))]
    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
    {
        var service = await db.Services
            .AsNoTracking()
            .Include(item => item.Category)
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

        return View(new ServiceDetailsViewModel { Service = service, IsOwner = isOwner,
            Reviews = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem.ServiceId == id), filter, $"/Services/Details/{id}") });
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
            .OrderByDescending(service => service.ServiceId)
            .ToListAsync();

        return View(services);
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public async Task<IActionResult> Create()
    {
        return View("Form", await BuildFormPageAsync(new ServiceFormModel(), isEditing: false));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(ServiceFormModel form)
    {
        if (!await db.Categories.AnyAsync(category => category.CategoryId == form.CategoryId))
        {
            ModelState.AddModelError(nameof(form.CategoryId), "Choose a valid category.");
        }

        if (!ModelState.IsValid)
        {
            return View("Form", await BuildFormPageAsync(form, isEditing: false));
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

        db.Services.Add(new Service
        {
            FreelancerId = userId,
            CategoryId = form.CategoryId,
            ServiceTitle = form.ServiceTitle.Trim(),
            Description = form.Description.Trim(),
            Price = form.Price,
            DeliveryDays = form.DeliveryDays,
            RevisionLimit = form.RevisionLimit,
            ServiceStatus = ServiceStatus.Active
        });

        await db.SaveChangesAsync();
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
            .SingleOrDefaultAsync(item => item.ServiceId == id && item.FreelancerId == userId);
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
        return View("Form", await BuildFormPageAsync(form, isEditing: true));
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
            .SingleOrDefaultAsync(item => item.ServiceId == form.ServiceId && item.FreelancerId == userId);
        if (service is null)
        {
            return NotFound();
        }

        if (!await db.Categories.AnyAsync(category => category.CategoryId == form.CategoryId))
        {
            ModelState.AddModelError(nameof(form.CategoryId), "Choose a valid category.");
        }

        if (!ModelState.IsValid)
        {
            return View("Form", await BuildFormPageAsync(form, isEditing: true));
        }

        service.CategoryId = form.CategoryId;
        service.ServiceTitle = form.ServiceTitle.Trim();
        service.Description = form.Description.Trim();
        service.Price = form.Price;
        service.DeliveryDays = form.DeliveryDays;
        service.RevisionLimit = form.RevisionLimit;
        await db.SaveChangesAsync();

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
            .SingleOrDefaultAsync(item => item.ServiceId == id && item.FreelancerId == userId);
        if (service is null)
        {
            return NotFound();
        }

        service.ServiceStatus = status;
        await db.SaveChangesAsync();
        return RedirectToAction(nameof(MyServices));
    }

    private async Task<ServiceFormPageViewModel> BuildFormPageAsync(ServiceFormModel form, bool isEditing)
    {
        return new ServiceFormPageViewModel
        {
            Form = form,
            IsEditing = isEditing,
            Categories = await db.Categories.AsNoTracking().OrderBy(category => category.CategoryName).ToListAsync()
        };
    }

    private bool TryGetUserId(out int userId)
    {
        return int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
    }
}
