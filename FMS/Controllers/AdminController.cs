using System.Security.Claims;
using FMS.Models;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Roles = nameof(UserRole.Admin))]
public sealed class AdminController(DB db, NotificationService notifications) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, string? roleFilter)
    {
        var users = db.Users.AsNoTracking();
        var normalizedSearch = search?.Trim();

        if (!string.IsNullOrWhiteSpace(normalizedSearch))
        {
            users = users.Where(user => user.FullName.Contains(normalizedSearch)
                || user.Email.Contains(normalizedSearch));
        }

        if (roleFilter is nameof(UserRole.Customer) or nameof(UserRole.Freelancer) or nameof(UserRole.Admin))
        {
            var role = Enum.Parse<UserRole>(roleFilter);
            users = users.Where(user => user.Role == role);
        }
        else
        {
            roleFilter = "";
        }

        var model = new AdminDashboardViewModel
        {
            Search = normalizedSearch,
            RoleFilter = roleFilter,
            TotalAccounts = await db.Users.CountAsync(),
            CustomerCount = await db.Users.CountAsync(user => user.Role == UserRole.Customer),
            FreelancerCount = await db.Users.CountAsync(user => user.Role == UserRole.Freelancer),
            AdminCount = await db.Users.CountAsync(user => user.Role == UserRole.Admin),
            Accounts = await users.OrderByDescending(user => user.CreatedAtUtc).ToListAsync()
        };

        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateRole(int id, UserRole role, string? search, string? roleFilter)
    {
        if (role is not (UserRole.Customer or UserRole.Freelancer))
        {
            return BadRequest("Admin accounts can only be provisioned through server configuration.");
        }

        var account = await db.Users.SingleOrDefaultAsync(user => user.Id == id);
        if (account is null)
        {
            return NotFound();
        }

        if (account.Role == UserRole.Admin)
        {
            return BadRequest("Admin roles cannot be changed from the account dashboard.");
        }

        account.Role = role;
        await db.SaveChangesAsync();

        TempData["AdminMessage"] = $"{account.FullName}'s role was updated to {role}.";
        return RedirectToAction(nameof(Index), new { search, roleFilter });
    }

    [HttpGet]
    public async Task<IActionResult> Payments()
    {
        return View(new AdminProjectPaymentsViewModel
        {
            PendingPayments = await db.ProjectPayments
                .AsNoTracking()
                .Where(payment => payment.PaymentStatus == PaymentStatus.Pending)
                .Include(payment => payment.JobRequest)
                .Include(payment => payment.CustomerProfile)
                    .ThenInclude(profile => profile.User)
                .Include(payment => payment.FreelancerProfile)
                    .ThenInclude(profile => profile.User)
                .OrderBy(payment => payment.PaymentDateUtc)
                .ToListAsync()
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyProjectPayment(int id)
    {
        var payment = await db.ProjectPayments
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id);
        if (payment is null)
        {
            return NotFound();
        }

        if (payment.PaymentStatus != PaymentStatus.Pending
            || string.IsNullOrWhiteSpace(payment.TransactionReference))
        {
            return BadRequest("Only pending payments with a transaction reference can be verified.");
        }

        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var adminId))
        {
            return Forbid();
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        payment.PaymentStatus = PaymentStatus.Successful;
        payment.VerifiedAtUtc = DateTime.UtcNow;
        payment.VerifiedByAdminId = adminId;
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["AdminMessage"] = "Project payment verified; both project participants were notified.";
        return RedirectToAction(nameof(Payments));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectProjectPayment(int id)
    {
        var payment = await db.ProjectPayments
            .SingleOrDefaultAsync(item => item.ProjectPaymentId == id);
        if (payment is null)
        {
            return NotFound();
        }

        if (payment.PaymentStatus != PaymentStatus.Pending)
        {
            return BadRequest("Only pending payments can be rejected.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        payment.PaymentStatus = PaymentStatus.Failed;
        payment.VerifiedAtUtc = null;
        payment.VerifiedByAdminId = null;
        await db.SaveChangesAsync();
        await notifications.NotifyProjectPaymentStatusAsync(payment.ProjectPaymentId);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        TempData["AdminMessage"] = "Project payment marked as unverified; the customer was notified.";
        return RedirectToAction(nameof(Payments));
    }
}