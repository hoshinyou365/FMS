using FMS.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FMS.Models;
using Microsoft.AspNetCore.Authorization;
using System.Security.Claims;

namespace FMS.Controllers;

[TypeFilter(typeof(ReviewErrorFilter))]
public sealed class FreelancersController(DB db) : Controller
{
    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpGet]
    public async Task<IActionResult> MatchingProfile(CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        var profile = await db.FreelancerProfiles.AsNoTracking().Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);
        return View(profile is null ? new FreelancerMatchingForm() : new FreelancerMatchingForm
        {
            Description = profile.Description, Experience = profile.Experience, HourlyRate = profile.HourlyRate,
            Availability = profile.Availability, ExperienceLevel = profile.ExperienceLevel,
            Languages = profile.Languages, TimeZoneId = profile.TimeZoneId,
            Skills = string.Join(", ", profile.FreelancerSkills.Select(item => item.Skill.SkillName))
        });
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MatchingProfile(FreelancerMatchingForm form, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Forbid();
        if (!ModelState.IsValid) return View(form);
        var profile = await db.FreelancerProfiles.Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);
        if (profile is null) { profile = new FreelancerProfile { FreelancerId = userId }; db.FreelancerProfiles.Add(profile); }
        profile.Description = RecommendationCriteria.Clean(form.Description);
        profile.Experience = RecommendationCriteria.Clean(form.Experience);
        profile.HourlyRate = form.HourlyRate; profile.Availability = form.Availability;
        profile.ExperienceLevel = form.ExperienceLevel;
        profile.Languages = RecommendationCriteria.Clean(string.Join(", ", RecommendationCriteria.Split(form.Languages)));
        profile.TimeZoneId = RecommendationCriteria.Clean(form.TimeZoneId);
        var names = RecommendationCriteria.Split(form.Skills);
        var normalizedNames = names.Select(name => name.ToUpperInvariant()).ToArray();
        var existing = await db.Skills.Where(skill => normalizedNames.Contains(skill.SkillName.ToUpper())).ToListAsync(token);
        db.FreelancerSkills.RemoveRange(profile.FreelancerSkills.Where(item => !names.Contains(item.Skill.SkillName, StringComparer.OrdinalIgnoreCase)));
        foreach (var name in names)
        {
            if (profile.FreelancerSkills.Any(item => item.Skill.SkillName.Equals(name, StringComparison.OrdinalIgnoreCase))) continue;
            var skill = existing.FirstOrDefault(item => item.SkillName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? new Skill { SkillName = name };
            profile.FreelancerSkills.Add(new FreelancerSkill { Skill = skill });
        }
        await db.SaveChangesAsync(token);
        TempData["MatchingProfileNotice"] = "Your professional profile has been updated.";
        return RedirectToAction(nameof(MatchingProfile));
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, [FromQuery] ReviewFilter filter)
    {
        var profile = await db.FreelancerProfiles.AsNoTracking().Include(item => item.User)
            .Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .Include(item => item.PortfolioItems).AsSplitQuery()
            .SingleOrDefaultAsync(item => item.FreelancerId == id && item.User.Role == UserRole.Freelancer && item.User.AccountStatus == AccountStatus.Active);
        if (profile is null)
        {
            Response.StatusCode = 404; ViewData["ReviewError"] = "This freelancer profile is unavailable.";
            return View("~/Views/Reviews/Error.cshtml");
        }
        return View(new FreelancerDetailsPage
        {
            Profile = profile,
            Services = await db.Services.AsNoTracking().Where(service => service.FreelancerId == id && service.ServiceStatus == ServiceStatus.Active)
                .OrderByDescending(service => service.ServiceId).ToListAsync(),
            Reviews = await ReviewQueries.PageAsync(ReviewQueries.Public(db.Reviews).Where(review => review.OrderItem.Service.FreelancerId == id), filter, $"/Freelancers/Details/{id}")
        });
    }
}
