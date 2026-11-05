using FMS.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace FMS.Controllers;

public sealed class AccountController(
    DB db,
    IPasswordHasher<User> passwordHasher) : Controller
{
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

        db.Users.Add(user);
        await db.SaveChangesAsync();
        await SignInAsync(user, isPersistent: false);

        return RedirectToRoleHome(user.Role);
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
        if (user is null)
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

        await SignInAsync(user, model.RememberMe);
        return RedirectToRoleHome(user.Role);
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
    public IActionResult CustomerDashboard()
    {
        return View("Dashboard", UserRole.Customer);
    }

    [Authorize(Roles = nameof(UserRole.Freelancer))]
    [HttpGet]
    public IActionResult FreelancerDashboard()
    {
        return View("Dashboard", UserRole.Freelancer);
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
            new(ClaimTypes.Role, user.Role.ToString())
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
            _ => Forbid()
        };
    }

    private static string NormalizeEmail(string email)
    {
        return email.Trim().ToUpperInvariant();
    }
}