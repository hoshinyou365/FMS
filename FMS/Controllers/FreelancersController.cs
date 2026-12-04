
using FMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace FMS.Controllers;

[TypeFilter(typeof(ReviewErrorFilter))]
public sealed class FreelancersController(DB db, PrivateFileStorage privateFiles) : Controller
{
    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpGet]
    public async Task<IActionResult> MatchingProfile(CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();

        var profile = await db.FreelancerProfiles.AsNoTracking()
            .Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .Include(item => item.ResumeFile)
            .Include(item => item.PortfolioItems)
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        ViewData["ResumeIsPublic"] = profile?.ResumeIsPublic ?? true;
        return View(profile is null ? new FreelancerMatchingForm() : new FreelancerMatchingForm
        {
            Description = profile.Description,
            Experience = profile.Experience,
            HourlyRate = profile.HourlyRate,
            Availability = profile.Availability,
            ExperienceLevel = profile.ExperienceLevel,
            Languages = profile.Languages,
            TimeZoneId = profile.TimeZoneId,
            Skills = string.Join(", ", profile.FreelancerSkills.Select(item => item.Skill.SkillName)),
            ResumeFile = profile.ResumeFile,
            PortfolioItems = profile.PortfolioItems.OrderByDescending(item => item.CreatedDate).ToList()
        });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> UploadResume(IFormFile? file, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        if (file is null)
            return BadRequest("Choose a CV file to upload.");

        PrivateFile storedFile;

        try
        {
            storedFile = await privateFiles.SaveAsync(file, userId, 10L * 1024 * 1024, token);
        }
        catch (InvalidDataException exception)
        {
            return BadRequest(exception.Message);
        }

        var profile = await db.FreelancerProfiles
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        if (profile is null)
        {
            profile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(profile);
        }

        db.PrivateFiles.Add(storedFile);
        profile.ResumeFile = storedFile;

        await db.SaveChangesAsync(token);

        TempData["MatchingProfileNotice"] = "Your CV was uploaded. It is public by default; you can lock it below.";

        return RedirectToAction(nameof(MatchingProfile));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateResumeVisibility(bool isPublic, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        var profile = await db.FreelancerProfiles.SingleOrDefaultAsync(item => item.FreelancerId == userId, token);
        if (profile is null || profile.ResumeFileId is null)
        {
            TempData["MatchingProfileNotice"] = "Upload a CV before changing its visibility.";
            return RedirectToAction(nameof(MatchingProfile));
        }
        profile.ResumeIsPublic = isPublic;
        await db.SaveChangesAsync(token);
        TempData["MatchingProfileNotice"] = isPublic
            ? "Your CV is now public on your freelancer profile."
            : "Your CV is locked. Only you, administrators and your contracted customer can access it.";
        return RedirectToAction(nameof(MatchingProfile));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    [RequestSizeLimit(12 * 1024 * 1024)]
    public async Task<IActionResult> SavePortfolio(PortfolioFormModel form, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var profile = await db.FreelancerProfiles
            .Include(item => item.PortfolioItems)
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        if (profile is null)
            return BadRequest("Save your professional profile first.");

        if (!ModelState.IsValid)
            return RedirectToAction(nameof(MatchingProfile));

        var portfolio = form.PortfolioId.HasValue
            ? profile.PortfolioItems.SingleOrDefault(item => item.PortfolioId == form.PortfolioId.Value)
            : null;

        if (form.PortfolioId.HasValue && portfolio is null)
            return NotFound();

        PrivateFile? storedFile = null;

        if (form.Attachment is { Length: > 0 } attachment)
        {
            try
            {
                storedFile = await privateFiles.SaveAsync(attachment, userId, 10L * 1024 * 1024, token);
            }
            catch (InvalidDataException exception)
            {
                TempData["MatchingProfileNotice"] = exception.Message;
                return RedirectToAction(nameof(MatchingProfile));
            }

            db.PrivateFiles.Add(storedFile);
        }

        if (portfolio is null)
        {
            portfolio = new Portfolio
            {
                FreelancerId = userId,
                ProjectTitle = form.ProjectTitle.Trim()
            };

            profile.PortfolioItems.Add(portfolio);
        }

        portfolio.ProjectTitle = form.ProjectTitle.Trim();
        portfolio.Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim();
        portfolio.ProjectUrl = string.IsNullOrWhiteSpace(form.ProjectUrl) ? null : form.ProjectUrl.Trim();

        if (storedFile is not null)
            portfolio.AttachmentFile = storedFile;

        await db.SaveChangesAsync(token);

        TempData["MatchingProfileNotice"] = "Your portfolio item was saved.";

        return RedirectToAction(nameof(MatchingProfile));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeletePortfolio(int id, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var item = await db.Portfolios.SingleOrDefaultAsync(portfolio =>
            portfolio.PortfolioId == id && portfolio.FreelancerId == userId, token);

        if (item is null)
            return NotFound();

        db.Portfolios.Remove(item);

        await db.SaveChangesAsync(token);

        TempData["MatchingProfileNotice"] = "The portfolio item was deleted.";

        return RedirectToAction(nameof(MatchingProfile));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MatchingProfile(FreelancerMatchingForm form, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        if (!ModelState.IsValid)
            return View(form);

        var profile = await db.FreelancerProfiles
            .Include(item => item.FreelancerSkills)
            .ThenInclude(item => item.Skill)
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        if (profile is null)
        {
            profile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(profile);
        }

        profile.Description = RecommendationCriteria.Clean(form.Description);
        profile.Experience = RecommendationCriteria.Clean(form.Experience);
        profile.HourlyRate = form.HourlyRate;
        profile.Availability = form.Availability;
        profile.ExperienceLevel = form.ExperienceLevel;
        profile.Languages = RecommendationCriteria.Clean(
            string.Join(", ", RecommendationCriteria.Split(form.Languages)));
        profile.TimeZoneId = RecommendationCriteria.Clean(form.TimeZoneId);

        var names = RecommendationCriteria.Split(form.Skills);
        var normalizedNames = names.Select(name => name.ToUpperInvariant()).ToArray();

        var existing = await db.Skills
            .Where(skill => normalizedNames.Contains(skill.SkillName.ToUpper()))
            .ToListAsync(token);

        db.FreelancerSkills.RemoveRange(
            profile.FreelancerSkills.Where(item =>
                !names.Contains(item.Skill.SkillName, StringComparer.OrdinalIgnoreCase)));

        foreach (var name in names)
        {
            if (profile.FreelancerSkills.Any(item =>
                item.Skill.SkillName.Equals(name, StringComparison.OrdinalIgnoreCase)))
                continue;

            var skill = existing.FirstOrDefault(item =>
                item.SkillName.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? new Skill { SkillName = name };

            profile.FreelancerSkills.Add(new FreelancerSkill { Skill = skill });
        }

        await db.SaveChangesAsync(token);

        TempData["MatchingProfileNotice"] = "Your professional profile has been updated.";

        return RedirectToAction("EditProfile", "Account");
    }

    // =====================================================
    // CLIENT: FIND FREELANCERS
    // =====================================================

    [Authorize(Roles = nameof(UserRole.Customer)), HttpGet]
    public async Task<IActionResult> FindFreelancers(
        string? search, CancellationToken token)
    {
        var query = db.FreelancerProfiles
            .AsNoTracking()
            .Include(profile => profile.User)
            .Include(profile => profile.FreelancerSkills)
                .ThenInclude(item => item.Skill)
            .Where(profile =>
                profile.User.Role == UserRole.Freelancer &&
                profile.User.AccountStatus == AccountStatus.Active);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var keyword = search.Trim();

            query = query.Where(profile =>
                profile.User.FullName.Contains(keyword) ||
                (profile.Description != null &&
                 profile.Description.Contains(keyword)) ||
                profile.FreelancerSkills.Any(item =>
                    item.Skill.SkillName.Contains(keyword)));
        }

        var freelancers = await query
            .OrderBy(profile => profile.User.FullName)
            .ToListAsync(token);
        var freelancerIds = freelancers.Select(profile => profile.FreelancerId).ToArray();
        var ratings = await ReviewQueries.Public(db.Reviews)
            .Select(review => new
            {
                FreelancerId = review.OrderItem != null
                    ? review.OrderItem.Service.FreelancerId
                    : review.JobRequest!.HiredFreelancerId!.Value,
                review.Rating
            })
            .Where(review => freelancerIds.Contains(review.FreelancerId))
            .GroupBy(review => review.FreelancerId)
            .Select(group => new { FreelancerId = group.Key, Average = group.Average(review => (double)review.Rating), Count = group.Count() })
            .ToDictionaryAsync(item => item.FreelancerId, item => new FreelancerRatingSummary(item.Average, item.Count), token);

        return View(new FreelancerDirectoryViewModel
        {
            Search = search,
            Freelancers = freelancers,
            Ratings = ratings
        });
    }

    // =====================================================
    // EXISTING: FREELANCER DETAILS
    // =====================================================

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
    {
        var profile = await db.FreelancerProfiles.AsNoTracking()
            .Include(item => item.User)
            .Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .Include(item => item.PortfolioItems)
            .Include(item => item.ResumeFile)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item =>
                item.FreelancerId == id &&
                item.User.Role == UserRole.Freelancer &&
                item.User.AccountStatus == AccountStatus.Active);

        if (profile is null)
        {
            Response.StatusCode = 404;
            ViewData["ReviewError"] = "This freelancer profile is unavailable.";
            return View("~/Views/Reviews/Error.cshtml");
        }

        ViewData["IsOwnProfile"] = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var viewerId) && viewerId == id;

        var reviews = await ReviewQueries.PageAsync(
            ReviewQueries.Public(db.Reviews).Where(review =>
                (review.OrderItem != null && review.OrderItem.Service.FreelancerId == id)
                || (review.JobRequest != null && review.JobRequest.HiredFreelancerId == id)),
            filter, $"/Freelancers/Details/{id}");
        if (User.IsInRole(nameof(UserRole.Customer))
            && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            await ReviewQueries.SetCustomerActionsAsync(db, reviews, userId, id);

        return View(new FreelancerDetailsPage
        {
            Profile = profile,
            Services = await db.Services.AsNoTracking()
                .Where(service =>
                    service.FreelancerId == id &&
                    service.ServiceStatus == ServiceStatus.Active)
                .OrderByDescending(service => service.ServiceId)
                .ToListAsync(),
            Reviews = reviews
        });
    }
}
