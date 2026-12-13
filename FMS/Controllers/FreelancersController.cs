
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
            .Include(item => item.ResumeFile)
            .Include(item => item.PortfolioItems)
            .Include(item => item.SupportedFiles).ThenInclude(item => item.PrivateFile)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        ViewData["ResumeIsPublic"] = profile?.ResumeIsPublic ?? true;
        return View(profile is null ? new FreelancerMatchingForm() : new FreelancerMatchingForm
        {
            ResumeFile = profile.ResumeFile,
            SupportedFiles = profile.SupportedFiles.OrderByDescending(item => item.UploadedAtUtc).ToList(),
            PortfolioItems = profile.PortfolioItems.OrderByDescending(item => item.CreatedDate).ToList()
        });
    }

    // Save the Professional Details form shown on Account/EditProfile.
    // The page previously posted to this route, but only a GET action existed,
    // which caused HTTP 405 when the freelancer clicked Save.
    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> MatchingProfile(FreelancerMatchingForm form, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        if (form is null)
            return BadRequest("The professional details form is missing. Please reload the page and try again.");

        // Normalize optional text values before saving.
        form.Headline = NormalizeOptionalText(form.Headline);
        form.Location = NormalizeOptionalText(form.Location);
        form.CoverImage = NormalizeOptionalText(form.CoverImage);
        form.Description = NormalizeOptionalText(form.Description);
        form.Education = NormalizeOptionalText(form.Education);
        form.Certifications = NormalizeOptionalText(form.Certifications);
        form.Experience = NormalizeOptionalText(form.Experience);
        form.Languages = NormalizeOptionalText(form.Languages);
        form.TimeZoneId = NormalizeOptionalText(form.TimeZoneId);

        if (!ModelState.IsValid)
        {
            var validationMessages = ModelState.Values
                .SelectMany(value => value.Errors)
                .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage)
                    ? "Please check the professional details and try again."
                    : error.ErrorMessage)
                .Distinct();

            TempData["MatchingProfileNotice"] = string.Join(" ", validationMessages);
            return RedirectToAction("EditProfile", "Account");
        }

        var skillNames = (form.Skills ?? string.Empty)
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var profile = await db.FreelancerProfiles
            .Include(item => item.FreelancerSkills)
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        if (profile is null)
        {
            profile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(profile);
        }

        profile.Headline = form.Headline;
        profile.Location = form.Location;
        profile.CoverImage = form.CoverImage;
        profile.Description = form.Description;
        profile.Education = form.Education;
        profile.Certifications = form.Certifications;
        profile.Experience = form.Experience;
        profile.HourlyRate = form.HourlyRate;
        profile.Availability = form.Availability;
        profile.ExperienceLevel = form.ExperienceLevel;
        profile.Languages = form.Languages;
        profile.TimeZoneId = form.TimeZoneId;

        // Replace the freelancer's skill links while reusing existing skill rows.
        db.FreelancerSkills.RemoveRange(profile.FreelancerSkills);
        profile.FreelancerSkills.Clear();

        if (skillNames.Count > 0)
        {
            var availableSkills = await db.Skills.ToListAsync(token);

            foreach (var skillName in skillNames)
            {
                var skill = availableSkills.FirstOrDefault(item =>
                    string.Equals(item.SkillName, skillName, StringComparison.OrdinalIgnoreCase));

                if (skill is null)
                {
                    skill = new Skill { SkillName = skillName };
                    db.Skills.Add(skill);
                    availableSkills.Add(skill);
                }

                profile.FreelancerSkills.Add(new FreelancerSkill
                {
                    FreelancerId = userId,
                    FreelancerProfile = profile,
                    Skill = skill
                });
            }
        }

        await db.SaveChangesAsync(token);

        TempData["MatchingProfileNotice"] = "Your professional details have been saved successfully.";
        return RedirectToAction("EditProfile", "Account");
    }

    private static string? NormalizeOptionalText(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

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
            var resumeFormats = new[] { ".pdf", ".docx", ".jpg", ".jpeg", ".png", ".webp" };
            await privateFiles.ValidateAsync(file, 10L * 1024 * 1024, token, resumeFormats);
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
    [RequestSizeLimit(60 * 1024 * 1024)]
    public async Task<IActionResult> UploadSupportedFiles(List<IFormFile>? files, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var uploads = files?.Where(file => file is { Length: > 0 }).ToList() ?? [];
        if (uploads.Count == 0)
        {
            TempData["MatchingProfileNotice"] = "Choose at least one supported file to upload.";
            return RedirectToAction(nameof(MatchingProfile));
        }
        if (uploads.Count > 5)
        {
            TempData["MatchingProfileNotice"] = "You can upload a maximum of five files at a time.";
            return RedirectToAction(nameof(MatchingProfile));
        }

        var supportedFormats = new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".docx", ".zip", ".mp4" };
        try
        {
            foreach (var file in uploads)
                await privateFiles.ValidateAsync(file, 10L * 1024 * 1024, token, supportedFormats);
        }
        catch (InvalidDataException exception)
        {
            TempData["MatchingProfileNotice"] = exception.Message;
            return RedirectToAction(nameof(MatchingProfile));
        }

        var existingSupportedFileCount = await db.FreelancerProfileAttachments
            .CountAsync(item => item.FreelancerId == userId, token);
        if (existingSupportedFileCount + uploads.Count > 5)
        {
            TempData["MatchingProfileNotice"] = $"You can keep up to five supported files. You currently have {existingSupportedFileCount}; remove an existing file before adding more.";
            return RedirectToAction(nameof(MatchingProfile));
        }

        var profile = await db.FreelancerProfiles
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);
        if (profile is null)
        {
            profile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(profile);
        }

        var storedFiles = new List<PrivateFile>();
        try
        {
            foreach (var upload in uploads)
            {
                var stored = await privateFiles.SaveAsync(upload, userId, 10L * 1024 * 1024, token);
                storedFiles.Add(stored);
                db.FreelancerProfileAttachments.Add(new FreelancerProfileAttachment
                {
                    FreelancerId = userId,
                    PrivateFile = stored
                });
            }

            await db.SaveChangesAsync(token);
        }
        catch
        {
            foreach (var stored in storedFiles)
                privateFiles.DeleteStoredFile(stored);
            throw;
        }

        TempData["MatchingProfileNotice"] = $"{storedFiles.Count} supported file(s) uploaded successfully.";
        return RedirectToAction(nameof(MatchingProfile));
    }

    [Authorize(Roles = nameof(UserRole.Freelancer)), HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteSupportedFile(int id, CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var attachment = await db.FreelancerProfileAttachments
            .Include(item => item.PrivateFile)
            .SingleOrDefaultAsync(item => item.FreelancerProfileAttachmentId == id
                && item.FreelancerId == userId, token);
        if (attachment is null) return NotFound();

        var storedFile = attachment.PrivateFile;
        db.FreelancerProfileAttachments.Remove(attachment);
        db.PrivateFiles.Remove(storedFile);
        await db.SaveChangesAsync(token);
        privateFiles.DeleteStoredFile(storedFile);

        TempData["MatchingProfileNotice"] = "The supported file was removed.";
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

        // Normalize optional fields before validation so blank optional URLs do not
        // prevent a portfolio item from being saved.
        form.ProjectTitle = form.ProjectTitle?.Trim() ?? string.Empty;
        form.Description = string.IsNullOrWhiteSpace(form.Description) ? null : form.Description.Trim();
        form.ImageUrl = string.IsNullOrWhiteSpace(form.ImageUrl) ? null : form.ImageUrl.Trim();
        form.ProjectUrl = string.IsNullOrWhiteSpace(form.ProjectUrl) ? null : form.ProjectUrl.Trim();
        if (form.ImageUrl is null) ModelState.Remove(nameof(form.ImageUrl));
        if (form.ProjectUrl is null) ModelState.Remove(nameof(form.ProjectUrl));

        if (!ModelState.IsValid)
        {
            var errors = ModelState.Values.SelectMany(value => value.Errors)
                .Select(error => error.ErrorMessage)
                .Where(message => !string.IsNullOrWhiteSpace(message))
                .Distinct();
            TempData["MatchingProfileNotice"] = string.Join(" ", errors);
            if (string.IsNullOrWhiteSpace(TempData["MatchingProfileNotice"]?.ToString()))
                TempData["MatchingProfileNotice"] = "Please enter a project title and check any supplied links.";
            return RedirectToAction("EditProfile", "Account");
        }

        // Ensure the freelancer profile exists before inserting a portfolio row.
        // FreelancerId is the signed-in user's ID and is also the profile's primary key.
        var profile = await db.FreelancerProfiles
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);
        if (profile is null)
        {
            profile = new FreelancerProfile { FreelancerId = userId };
            db.FreelancerProfiles.Add(profile);
            await db.SaveChangesAsync(token);
        }

        Portfolio? portfolio = null;
        if (form.PortfolioId.HasValue)
        {
            portfolio = await db.Portfolios.SingleOrDefaultAsync(item =>
                item.PortfolioId == form.PortfolioId.Value && item.FreelancerId == userId, token);
            if (portfolio is null)
                return NotFound();
        }

        PrivateFile? storedFile = null;
        if (form.Attachment is { Length: > 0 } attachment)
        {
            try
            {
                var portfolioFormats = new[] { ".pdf", ".jpg", ".jpeg", ".png", ".webp", ".docx", ".zip", ".mp4" };
                await privateFiles.ValidateAsync(attachment, 10L * 1024 * 1024, token, portfolioFormats);
                storedFile = await privateFiles.SaveAsync(attachment, userId, 10L * 1024 * 1024, token);
            }
            catch (InvalidDataException exception)
            {
                TempData["MatchingProfileNotice"] = exception.Message;
                return RedirectToAction("EditProfile", "Account");
            }
            db.PrivateFiles.Add(storedFile);
        }

        if (portfolio is null)
        {
            portfolio = new Portfolio
            {
                FreelancerId = userId,
                ProjectTitle = form.ProjectTitle
            };
            db.Portfolios.Add(portfolio);
        }

        portfolio.ProjectTitle = form.ProjectTitle;
        portfolio.Description = form.Description;
        portfolio.ProjectUrl = form.ProjectUrl;
        portfolio.ImageUrl = form.ImageUrl;
        if (storedFile is not null)
            portfolio.AttachmentFile = storedFile;

        await db.SaveChangesAsync(token);

        TempData["MatchingProfileNotice"] = "Portfolio project saved successfully. Customers can now see it on your freelancer profile.";
        return RedirectToAction("EditProfile", "Account");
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
                .ThenInclude(item => item.AttachmentFile)
            .Include(item => item.SupportedFiles)
                .ThenInclude(item => item.PrivateFile)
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

        // Load public portfolio records explicitly for the profile page. This keeps
        // the customer-facing page in sync immediately after a freelancer saves work.
        profile.PortfolioItems = await db.Portfolios.AsNoTracking()
            .Where(item => item.FreelancerId == id)
            .Include(item => item.AttachmentFile)
            .OrderByDescending(item => item.CreatedDate)
            .ToListAsync();

        var isOwnProfile = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var viewerId) && viewerId == id;
        var isAdmin = User.IsInRole(nameof(UserRole.Admin)) || User.IsInRole(nameof(UserRole.SuperAdmin));
        var hasAcceptedHire = User.IsInRole(nameof(UserRole.Customer)) && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId)
            && await db.JobRequests.AnyAsync(job => job.HiredFreelancerId == id && job.CustomerId == customerId
                && job.Contracts.Any(contract => contract.ClientAcceptedAtUtc.HasValue && contract.FreelancerAcceptedAtUtc.HasValue));
        ViewData["IsOwnProfile"] = isOwnProfile;
        ViewData["CanViewResume"] = profile.ResumeIsPublic || isOwnProfile || isAdmin || hasAcceptedHire;

        var completedJobCount = await db.JobRequests.CountAsync(job => job.HiredFreelancerId == id
            && (job.ProjectApprovedAtUtc.HasValue || job.Contracts.Any(contract => contract.ContractStatus == ProjectContractStatus.Completed)));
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
            Reviews = reviews,
            CompletedJobCount = completedJobCount
        });
    }

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> DownloadCvAsPdf(int id, CancellationToken token)
    {
        var profile = await db.FreelancerProfiles.AsNoTracking()
            .Include(item => item.User)
            .Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .Include(item => item.PortfolioItems)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.FreelancerId == id && item.User.Role == UserRole.Freelancer
                && item.User.AccountStatus == AccountStatus.Active, token);
        if (profile is null) return NotFound();
        var own = int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var viewerId) && viewerId == id;
        var admin = User.IsInRole(nameof(UserRole.Admin)) || User.IsInRole(nameof(UserRole.SuperAdmin));
        var hiredClient = User.IsInRole(nameof(UserRole.Customer)) && int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var customerId)
            && await db.JobRequests.AnyAsync(job => job.HiredFreelancerId == id && job.CustomerId == customerId
                && job.Contracts.Any(contract => contract.ClientAcceptedAtUtc.HasValue && contract.FreelancerAcceptedAtUtc.HasValue), token);
        if (!profile.ResumeIsPublic && !own && !admin && !hiredClient) return NotFound();

        var lines = new List<string>
        {
            profile.User.FullName,
            profile.Headline ?? "Freelance Professional",
            profile.Location ?? "",
            "",
            "ABOUT", profile.Description ?? "No professional introduction provided.",
            "", "WORK EXPERIENCE", profile.Experience ?? "Not provided",
            "", "SKILLS", string.Join(", ", profile.FreelancerSkills.Select(item => item.Skill.SkillName)),
            "", "EDUCATION", profile.Education ?? "Not provided",
            "", "CERTIFICATIONS", profile.Certifications ?? "Not provided",
            "", "LANGUAGES", profile.Languages ?? "Not provided",
            "", "HOURLY RATE", profile.HourlyRate.HasValue ? $"RM {profile.HourlyRate.Value.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("en-MY"))}" : "Not provided",
            "", "PORTFOLIO"
        };
        lines.AddRange(profile.PortfolioItems.OrderByDescending(item => item.CreatedDate)
            .Select(item => $"{item.ProjectTitle}: {item.Description}"));
        return File(CvPdfGenerator.Generate(lines), "application/pdf", $"{SanitizeFileName(profile.User.FullName)}-CV.pdf");
    }

    private static string SanitizeFileName(string value) => string.Concat(value.Where(char.IsLetterOrDigit).Take(40));
}
