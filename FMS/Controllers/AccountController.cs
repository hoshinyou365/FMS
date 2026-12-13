using FMS.Services;
using FMS.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.Json;
using System.Net.Mail;

namespace FMS.Controllers;

public sealed class AccountController(
    DB db,
    IPasswordHasher<User> passwordHasher,
    IWebHostEnvironment environment,
    GeminiProfileIntroductionService geminiProfileIntroduction,
    PasswordResetEmailSender passwordResetEmailSender,
    IDataProtectionProvider dataProtectionProvider,
    ILogger<AccountController> logger) : Controller
{
    private const long MaxProfilePhotoLength = 5 * 1024 * 1024;
    private const string ProfilePhotoDirectory = "uploads/profiles";
    private static readonly TimeSpan PasswordResetTokenLifetime = TimeSpan.FromHours(1);
    private readonly IDataProtector passwordResetProtector =
        dataProtectionProvider.CreateProtector("FMS.PasswordReset.v1");

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Register(UserRole? role = null)
    {
        if (role is not (UserRole.Customer or UserRole.Freelancer))
        {
            role = null;
        }

        return View(new RegisterViewModel { Role = role });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Register(RegisterViewModel model)
    {
        model.FullName = model.FullName?.Trim() ?? string.Empty;
        model.Email = model.Email?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(model.Email) || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(model.Email))
            ModelState.AddModelError(nameof(model.Email), "Enter a valid email address.");
        if (string.IsNullOrWhiteSpace(model.Password))
            ModelState.AddModelError(nameof(model.Password), "Enter a password.");
        if (!string.Equals(model.Password, model.ConfirmPassword, StringComparison.Ordinal))
            ModelState.AddModelError(nameof(model.ConfirmPassword), "The password and confirmation do not match.");
        if (model.FullName.Length < 2)
            ModelState.AddModelError(nameof(model.FullName), "Enter a name containing at least 2 characters.");
        if (model.Role is not (UserRole.Customer or UserRole.Freelancer))
        {
            ModelState.AddModelError(nameof(model.Role), "Choose Customer or Freelancer.");
        }

        if (!ModelState.IsValid || !model.Role.HasValue)
        {
            return View(model);
        }

        var normalizedEmail = NormalizeEmail(model.Email);
        if (await db.Users.AnyAsync(user => user.NormalizedEmail == normalizedEmail))
        {
            ModelState.AddModelError(nameof(model.Email), "An account with this email already exists.");
            return View(model);
        }

        var user = new User
        {
            FullName = model.FullName.Trim(),
            Email = model.Email.Trim(),
            NormalizedEmail = normalizedEmail,
            PasswordHash = "",
            Role = model.Role.Value,
            CreatedAtUtc = DateTime.UtcNow
        };
        user.PasswordHash = passwordHasher.HashPassword(user, model.Password);

        // Every freelancer account starts with an empty profile row in the same
        // database save. Profile details remain optional and can be completed later.
        if (user.Role == UserRole.Freelancer)
            user.FreelancerProfile = new FreelancerProfile();

        db.Users.Add(user);
        await db.SaveChangesAsync();

        // Registration creates the account but does not authenticate the user.
        // The user must sign in manually from the login page.
        TempData["RegistrationSuccess"] =
            "Registration successful! Your account has been created. You can now log in.";
        return RedirectToAction(nameof(Login));
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult Login()
    {
        return View(new LoginViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        var normalizedEmail = NormalizeEmail(model.Email);
        var user = await db.Users.SingleOrDefaultAsync(account => account.NormalizedEmail == normalizedEmail);
        if (user is null || user.AccountStatus != AccountStatus.Active || !Enum.IsDefined(user.Role))
        {
            ModelState.AddModelError(string.Empty, "Email or password is incorrect.");
            return View(model);
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, model.Password);
        if (verification == PasswordVerificationResult.Failed)
        {
            ModelState.AddModelError(string.Empty, "Email or password is incorrect.");
            return View(model);
        }

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            user.PasswordHash = passwordHasher.HashPassword(user, model.Password);
            await db.SaveChangesAsync();
        }

        // Backfill older freelancer accounts that were created before profile
        // rows were automatically created during registration.
        if (user.Role == UserRole.Freelancer
            && !await db.FreelancerProfiles.AnyAsync(profile => profile.FreelancerId == user.Id))
        {
            db.FreelancerProfiles.Add(new FreelancerProfile { FreelancerId = user.Id });
            await db.SaveChangesAsync();
        }

        await SignInAsync(user, model.RememberMe);
        return RedirectToRoleHome(user.Role);
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult ForgotPassword()
    {
        return View(new ForgotPasswordViewModel());
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting("password-reset")]
    public async Task<IActionResult> ForgotPassword(
        ForgotPasswordViewModel model,
        CancellationToken token)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        if (passwordResetEmailSender.ConfigurationError is string configurationError)
        {
            ModelState.AddModelError(string.Empty, configurationError);
            return View(model);
        }

        var normalizedEmail = NormalizeEmail(model.Email);
        var user = await db.Users.SingleOrDefaultAsync(
            account => account.NormalizedEmail == normalizedEmail
                && account.AccountStatus == AccountStatus.Active,
            token);

        if (user is not null)
        {
            var resetToken = CreatePasswordResetToken(user);
            var resetUrl = passwordResetEmailSender.CreateResetUrl(resetToken);

            try
            {
                await passwordResetEmailSender.SendPasswordResetAsync(
                    user.Email,
                    user.FullName,
                    resetUrl,
                    token);
            }
            catch (SmtpException exception)
            {
                logger.LogError(exception, "Password reset email delivery failed.");
                ModelState.AddModelError(
                    string.Empty,
                    "The reset email could not be sent right now. Please try again later.");
                return View(model);
            }
        }

        TempData["PasswordResetNotice"] =
            "If an active account uses that email, a password reset link has been sent.";
        return RedirectToAction(nameof(ForgotPassword));
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> ResetPassword(string? token, CancellationToken cancellationToken)
    {
        if (!TryReadPasswordResetToken(token, out var resetData))
        {
            return InvalidPasswordReset();
        }

        var userExists = await db.Users.AsNoTracking().AnyAsync(
            user => user.Id == resetData.UserId
                && user.AccountStatus == AccountStatus.Active
                && user.AuthorizationVersion == resetData.AuthorizationVersion,
            cancellationToken);

        if (!userExists)
        {
            return InvalidPasswordReset();
        }

        return View(new ResetPasswordViewModel { Token = token! });
    }

    [AllowAnonymous]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordViewModel model,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
        {
            return View(model);
        }

        if (!TryReadPasswordResetToken(model.Token, out var resetData))
        {
            return InvalidPasswordReset(model);
        }

        var user = await db.Users.SingleOrDefaultAsync(
            account => account.Id == resetData.UserId
                && account.AccountStatus == AccountStatus.Active
                && account.AuthorizationVersion == resetData.AuthorizationVersion,
            cancellationToken);

        if (user is null)
        {
            return InvalidPasswordReset(model);
        }

        user.PasswordHash = passwordHasher.HashPassword(user, model.Password);
        user.AuthorizationVersion = checked(user.AuthorizationVersion + 1);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return InvalidPasswordReset(model);
        }

        TempData["PasswordResetNotice"] = "Your password has been reset. Sign in with your new password.";
        return RedirectToAction(nameof(Login));
    }


    [Authorize]
    [HttpGet]
    public async Task<IActionResult> EditProfile(CancellationToken token)
    {
        var user = await GetCurrentUserAsync();

        if (user is null)
        {
            return NotFound();
        }

        var model = new ProfileManagementViewModel
        {
            PersonalInfo = new EditProfileViewModel
            {
                FullName = user.FullName,
                Email = user.Email,
                PhoneNumber = user.PhoneNumber,
                ProfilePicture = user.ProfilePicture,
                Role = user.Role
            }
        };

        if (user.Role == UserRole.Freelancer)
        {
            var profile = await db.FreelancerProfiles
                .AsNoTracking()
                .Include(item => item.FreelancerSkills)
                    .ThenInclude(item => item.Skill)
                .Include(item => item.ResumeFile)
                .Include(item => item.PortfolioItems)
                .AsSplitQuery()
                .SingleOrDefaultAsync(
                    item => item.FreelancerId == user.Id, token);

            if (profile is not null)
            {
                model.ProfessionalInfo = new FreelancerMatchingForm
                {
                    Description = profile.Description,
                    Headline = profile.Headline,
                    Location = profile.Location,
                    CoverImage = profile.CoverImage,
                    Education = profile.Education,
                    Certifications = profile.Certifications,
                    Experience = profile.Experience,
                    HourlyRate = profile.HourlyRate,
                    Availability = profile.Availability,
                    ExperienceLevel = profile.ExperienceLevel,
                    Languages = profile.Languages,
                    TimeZoneId = profile.TimeZoneId,
                    Skills = string.Join(", ",
                        profile.FreelancerSkills.Select(item => item.Skill.SkillName)),
                    ResumeFile = profile.ResumeFile,
                    PortfolioItems = profile.PortfolioItems
                        .OrderByDescending(item => item.CreatedDate)
                        .ToList()
                };
            }
        }

        return View(model);
    }



    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> GenerateProfileIntroduction(CancellationToken token)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var profile = await db.FreelancerProfiles
            .AsNoTracking()
            .Include(item => item.FreelancerSkills).ThenInclude(item => item.Skill)
            .Include(item => item.Services)
            .Include(item => item.PortfolioItems)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.FreelancerId == userId, token);

        if (profile is null)
            return BadRequest(new { message = "Please save your professional profile information first." });

        var user = await db.Users.AsNoTracking()
            .Where(item => item.Id == userId)
            .Select(item => new { item.FullName })
            .SingleAsync(token);

        try
        {
            var introduction = await geminiProfileIntroduction.GenerateAsync(
                user.FullName,
                profile.Experience,
                profile.ExperienceLevel?.ToString(),
                profile.Languages,
                profile.FreelancerSkills.Select(item => item.Skill.SkillName),
                profile.Services.Select(item => (item.ServiceTitle, item.Description)),
                profile.PortfolioItems.Select(item => (item.ProjectTitle, item.Description ?? "")),
                token);

            return Json(new { introduction });
        }
        catch (InvalidOperationException exception)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new { message = exception.Message });
        }
        catch (HttpRequestException exception)
        {
            // Keep provider details in the server log only; never expose the API key or raw response to the browser.
            Console.Error.WriteLine($"Gemini profile introduction request failed: {exception.Message}");
            return StatusCode(StatusCodes.Status502BadGateway,
                new { message = "The AI service is temporarily unavailable. Please try again later." });
        }
        catch (JsonException exception)
        {
            Console.Error.WriteLine($"Gemini profile introduction response could not be read: {exception.Message}");
            return StatusCode(StatusCodes.Status502BadGateway,
                new { message = "The AI returned an unexpected response. Please try again." });
        }
    }

    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<IActionResult> EditProfile(ProfileManagementViewModel pageModel)
    {
        if (pageModel?.PersonalInfo is null)
            return BadRequest("The profile form is incomplete. Reload the profile page and try again.");

        var model = pageModel.PersonalInfo;

        var user = await GetCurrentUserAsync();
        if (user is null)
        {
            return NotFound();
        }

        model.Role = user.Role;
        model.ProfilePicture = user.ProfilePicture;
        model.FullName = model.FullName?.Trim() ?? string.Empty;
        model.Email = model.Email?.Trim() ?? string.Empty;
        model.PhoneNumber = string.IsNullOrWhiteSpace(model.PhoneNumber) ? null : model.PhoneNumber.Trim();
        if (model.FullName.Length < 2)
            ModelState.AddModelError("PersonalInfo.FullName", "Enter a name containing at least 2 characters.");

        if (!ModelState.IsValid)
        {
            return View(pageModel);
        }

        var normalizedEmail = NormalizeEmail(model.Email);

        if (await db.Users.AnyAsync(account =>
            account.Id != user.Id && account.NormalizedEmail == normalizedEmail))
        {
            ModelState.AddModelError(
                "PersonalInfo.Email",
                "An account with this email already exists.");

            return View(pageModel);
        }

        string? newProfilePicture = null;

        if (model.ProfilePhoto is not null)
        {
            if (!TryGetProfilePhotoExtension(
                model.ProfilePhoto,
                out var extension,
                out var error))
            {
                ModelState.AddModelError(
                    "PersonalInfo.ProfilePhoto",
                    error);

                return View(pageModel);
            }

            newProfilePicture = await SaveProfilePhotoAsync(
                model.ProfilePhoto,
                extension);
        }

        var oldProfilePicture = user.ProfilePicture;

        user.FullName = model.FullName.Trim();
        user.Email = model.Email.Trim();
        user.NormalizedEmail = normalizedEmail;

        user.PhoneNumber = string.IsNullOrWhiteSpace(model.PhoneNumber)
            ? null
            : model.PhoneNumber.Trim();

        if (newProfilePicture is not null)
        {
            user.ProfilePicture = newProfilePicture;
        }

        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            if (newProfilePicture is not null)
            {
                DeleteProfilePhoto(newProfilePicture);
            }

            throw;
        }

        if (newProfilePicture is not null &&
            oldProfilePicture is not null)
        {
            DeleteProfilePhoto(oldProfilePicture);
        }

        var authentication = await HttpContext.AuthenticateAsync(
            CookieAuthenticationDefaults.AuthenticationScheme);

        await SignInAsync(
            user,
            authentication.Properties?.IsPersistent ?? false);

        TempData["ProfileSaved"] = "Your profile has been updated.";

        return RedirectToAction(nameof(EditProfile));
    }


    [Authorize]
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToAction("Index", "Home");
    }

    [Authorize]
    [HttpGet]
    public IActionResult Dashboard()
    {
        if (User.IsSuperAdmin())
        {
            return RedirectToAction("Index", "SuperAdmin");
        }
        if (User.IsInRole(nameof(UserRole.Customer)))
        {
            return RedirectToAction(nameof(CustomerDashboard));
        }

        if (User.IsInRole(nameof(UserRole.Freelancer)))
        {
            return RedirectToAction(nameof(FreelancerDashboard));
        }

        if (User.IsInRole(nameof(UserRole.Admin)))
        {
            return RedirectToAction("Index", "Admin");
        }

        return Forbid();
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public Task<IActionResult> CustomerDashboard() => ParticipantDashboard(true);

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public Task<IActionResult> FreelancerDashboard() => ParticipantDashboard(false);

    private async Task<IActionResult> ParticipantDashboard(bool customer)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Forbid();

        var jobs = db.JobRequests.Where(j => customer ? j.CustomerId == userId
            : j.HiredFreelancerId == userId || j.Proposals.Any(p => p.FreelancerId == userId));
        var tasks = (await ProjectTasks.ForAsync(db, jobs.OrderByDescending(j => j.CreatedAtUtc), customer, userId)).Values.ToList();
        if (customer)
        {
            var conversations = await db.CustomerEnquiries.AsNoTracking()
                .Where(e => e.CustomerId == userId && e.Status != EnquiryStatus.Closed)
                .OrderByDescending(e => e.UpdatedAtUtc)
                .Select(e => new {
                    e.CustomerEnquiryId,
                    e.Subject,
                    e.Status,
                    StaffReplied = e.Replies
                    .OrderByDescending(r => r.CreatedAtUtc).ThenByDescending(r => r.EnquiryReplyId)
                    .Select(r => r.IsStaffReply).FirstOrDefault()
                }).ToListAsync();
            tasks.AddRange(conversations.Select(e => new WorkspaceTask(e.Subject, e.Status.Label(),
                e.StaffReplied ? "Support replied. Read the message, follow up or close your enquiry." : "Your enquiry is with support.",
                e.StaffReplied ? "Read support reply" : "View enquiry", $"/Enquiries/Details/{e.CustomerEnquiryId}", e.StaffReplied)));
        }
        return View("Dashboard", tasks.OrderByDescending(t => t.YourTurn).ToList());
    }

    private async Task<User?> GetCurrentUserAsync()
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdClaim, out var userId))
        {
            return null;
        }

        return await db.Users.SingleOrDefaultAsync(user => user.Id == userId);
    }

    private static bool TryGetProfilePhotoExtension(IFormFile file, out string extension, out string error)
    {
        extension = "";
        error = "";

        if (file.Length == 0)
        {
            error = "Choose a photo to upload.";
            return false;
        }

        if (file.Length > MaxProfilePhotoLength)
        {
            error = "Profile photos must be 5 MB or smaller.";
            return false;
        }

        var fileExtension = Path.GetExtension(file.FileName).ToLowerInvariant();
        var header = new byte[12];
        using var stream = file.OpenReadStream();
        var bytesRead = 0;
        while (bytesRead < header.Length)
        {
            var read = stream.Read(header, bytesRead, header.Length - bytesRead);
            if (read == 0)
            {
                break;
            }

            bytesRead += read;
        }

        var isJpeg = fileExtension is ".jpg" or ".jpeg"
            && bytesRead >= 3
            && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        var isPng = fileExtension == ".png"
            && bytesRead >= 8
            && header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
        var isWebp = fileExtension == ".webp"
            && bytesRead >= 12
            && header.AsSpan(0, 4).SequenceEqual("RIFF"u8)
            && header.AsSpan(8, 4).SequenceEqual("WEBP"u8);

        if (isJpeg)
        {
            extension = fileExtension;
            return true;
        }

        if (isPng || isWebp)
        {
            extension = fileExtension;
            return true;
        }

        error = "Use a JPG, PNG, or WebP image.";
        return false;
    }

    private async Task<string> SaveProfilePhotoAsync(IFormFile file, string extension)
    {
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var relativePath = $"/{ProfilePhotoDirectory}/{fileName}";
        var directoryPath = Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "uploads", "profiles");
        Directory.CreateDirectory(directoryPath);

        await using var output = new FileStream(
            Path.Combine(directoryPath, fileName),
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None);
        await file.CopyToAsync(output);

        return relativePath;
    }

    private void DeleteProfilePhoto(string profilePicture)
    {
        var prefix = $"/{ProfilePhotoDirectory}/";
        if (!profilePicture.StartsWith(prefix, StringComparison.Ordinal))
        {
            return;
        }

        var fileName = profilePicture[prefix.Length..];
        if (fileName != Path.GetFileName(fileName))
        {
            return;
        }

        var webRoot = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        var filePath = Path.Combine(webRoot, "uploads", "profiles", fileName);
        if (System.IO.File.Exists(filePath))
        {
            System.IO.File.Delete(filePath);
        }
    }

    [AllowAnonymous]
    [HttpGet]
    public IActionResult AccessDenied()
    {
        return View();
    }

    private async Task SignInAsync(User user, bool isPersistent)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.FullName),
            new(ClaimTypes.Email, user.Email),
            new(ClaimTypes.Role, user.Role.ToString()),
            new(FmsAuthentication.VersionClaim, user.AuthorizationVersion.ToString(System.Globalization.CultureInfo.InvariantCulture))
        };
        var identity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties { IsPersistent = isPersistent });
    }

    private IActionResult RedirectToRoleHome(UserRole role)
    {
        return role switch
        {
            UserRole.Customer => RedirectToAction(nameof(CustomerDashboard)),
            UserRole.Freelancer => RedirectToAction(nameof(FreelancerDashboard)),
            UserRole.Admin => RedirectToAction("Index", "Admin"),
            UserRole.SuperAdmin => RedirectToAction("Index", "SuperAdmin"),
            _ => Forbid()
        };
    }

    private static string NormalizeEmail(string email)
    {
        return email.Trim().ToUpperInvariant();
    }

    private string CreatePasswordResetToken(User user)
    {
        var payload = new PasswordResetToken(
            user.Id,
            user.AuthorizationVersion,
            DateTimeOffset.UtcNow.Add(PasswordResetTokenLifetime).ToUnixTimeSeconds());
        return passwordResetProtector.Protect(JsonSerializer.Serialize(payload));
    }

    private bool TryReadPasswordResetToken(string? token, out PasswordResetToken resetData)
    {
        resetData = default!;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        try
        {
            var payload = passwordResetProtector.Unprotect(token);
            var parsed = JsonSerializer.Deserialize<PasswordResetToken>(payload);
            if (parsed is null
                || parsed.UserId <= 0
                || parsed.AuthorizationVersion < 0
                || parsed.ExpiresAtUnixSeconds <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                return false;
            }

            resetData = parsed;
            return true;
        }
        catch (CryptographicException)
        {
            return false;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private IActionResult InvalidPasswordReset(ResetPasswordViewModel? model = null)
    {
        ViewData["InvalidPasswordReset"] = true;
        ModelState.AddModelError(
            string.Empty,
            "This password reset link is invalid or has expired. Request a new link.");
        return View("ResetPassword", model ?? new ResetPasswordViewModel());
    }

    private sealed record PasswordResetToken(
        int UserId,
        long AuthorizationVersion,
        long ExpiresAtUnixSeconds);
}
