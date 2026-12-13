using System.Security.Claims;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize(Policy = AccessControl.SuperAdmins)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class SuperAdminController(DB db, AccountAdministrationService accounts, ILogger<SuperAdminController> logger) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, UserRole? role, AccountStatus? status, int page = 1, CancellationToken token = default)
    {
        search = CleanSearch(search);
        if (role.HasValue && !Enum.IsDefined(role.Value)) role = null;
        if (status.HasValue && !Enum.IsDefined(status.Value)) status = null;
        var all = db.Users.AsNoTracking();
        var filtered = all;
        if (!string.IsNullOrEmpty(search)) filtered = filtered.Where(user => user.FullName.Contains(search) || user.Email.Contains(search));
        if (role.HasValue) filtered = filtered.Where(user => user.Role == role.Value);
        if (status.HasValue) filtered = filtered.Where(user => user.AccountStatus == status.Value);
        var count = await filtered.CountAsync(token);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(count / 20d)));
        return View(new SuperAdminDashboard
        {
            Search = search, Role = role, Status = status, Page = page, TotalFiltered = count,
            TotalAccounts = await all.CountAsync(token),
            RoleCounts = await all.GroupBy(user => user.Role).Select(group => new { Role = group.Key, Count = group.Count() }).ToDictionaryAsync(group => group.Role, group => group.Count, token),
            StatusCounts = await all.GroupBy(user => user.AccountStatus).Select(group => new { Status = group.Key, Count = group.Count() }).ToDictionaryAsync(group => group.Status, group => group.Count, token),
            Accounts = await filtered.OrderByDescending(user => user.CreatedAtUtc).ThenByDescending(user => user.Id).Skip((page - 1) * 20).Take(20).ToListAsync(token)
        });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id, CancellationToken token)
    {
        var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, token);
        return account is null ? NotFound() : View(account);
    }

    [HttpGet]
    public async Task<IActionResult> Audit(string? search, int page = 1, CancellationToken token = default)
    {
        search = CleanSearch(search);
        var entries = db.AccountAudits.AsNoTracking();
        if (!string.IsNullOrEmpty(search))
            entries = entries.Where(entry => entry.Actor.FullName.Contains(search) || entry.Actor.Email.Contains(search)
                || entry.Target.FullName.Contains(search) || entry.Target.Email.Contains(search)
                || entry.Reason.Contains(search) || entry.Action.Contains(search));
        var count = await entries.CountAsync(token);
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(count / 20d)));
        return View(new AccountAuditPage
        {
            Search = search, Page = page, TotalFiltered = count,
            Entries = await entries.Include(entry => entry.Actor).Include(entry => entry.Target)
                .OrderByDescending(entry => entry.OccurredAtUtc).ThenByDescending(entry => entry.AccountAuditId)
                .Skip((page - 1) * 20).Take(20).ToListAsync(token)
        });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateRole(int id, AccountRoleChange form, CancellationToken token) =>
        Change(id, form.Role, null, form.Reason, form.ExpectedVersion, token);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> UpdateStatus(int id, AccountStatusChange form, CancellationToken token) =>
        Change(id, null, form.Status, form.Reason, form.ExpectedVersion, token);

    // Explicit access-denial action for SuperAdmin account management.
    // It uses the existing audited suspension workflow and does not alter the database schema.
    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> DenyAccess(int id, AccountStatusChange form, CancellationToken token) =>
        Change(id, null, AccountStatus.Suspended, form.Reason, form.ExpectedVersion, token);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> RestoreAccess(int id, AccountStatusChange form, CancellationToken token) =>
        Change(id, null, AccountStatus.Active, form.Reason, form.ExpectedVersion, token);

    private async Task<IActionResult> Change(int id, UserRole? role, AccountStatus? status, string reason, long? version, CancellationToken token)
    {
        if (!ModelState.IsValid || !version.HasValue) return BadRequest("Provide a valid change, a reason of 5 to 500 characters, and the current account version.");
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Forbid();
        try
        {
            var result = await accounts.ChangeAsync(actorId, id, role, status, reason, version.Value, token);
            if (!result.Succeeded)
            {
                TempData["AccountError"] = result.Message;
                Response.StatusCode = result.StatusCode;
                var account = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == id, token);
                return account is null ? NotFound() : View("Details", account);
            }
            TempData["AccountMessage"] = result.Message;
            return RedirectToAction(nameof(Details), new { id });
        }
        catch (Exception exception) when (EnquiryErrorFilter.IsDatabaseError(exception))
        {
            // Never log posted reasons, account objects, or authentication material.
            logger.LogWarning("Account change failed for target {TargetId}; failure type {FailureType}.", id, exception.GetType().Name);
            TempData["AccountError"] = "The change could not be saved. Reload the account and try again.";
            return RedirectToAction(nameof(Details), new { id });
        }
    }

    private static string? CleanSearch(string? search) => search?.Trim() is { Length: > 200 } text ? text[..200] : search?.Trim();
}
