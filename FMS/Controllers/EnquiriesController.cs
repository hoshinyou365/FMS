using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using FMS.Services;

namespace FMS.Controllers;

[Authorize(Roles = AccessControl.SupportRoles)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[TypeFilter(typeof(EnquiryErrorFilter))]
public sealed class EnquiriesController(DB db, NotificationService notifications, ILogger<EnquiriesController> logger) : Controller
{
    private bool IsAdmin => User.IsAdministrator();
    private int CurrentUserId => int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : 0;
    private IQueryable<CustomerEnquiry> AccessibleEnquiries => db.CustomerEnquiries
        .Where(enquiry => IsAdmin || enquiry.CustomerId == CurrentUserId);

    [HttpGet]
    public async Task<IActionResult> Index(string? search, EnquiryStatus? status, EnquiryPriority? priority, int page = 1)
    {
        search = search?.Trim();
        if (search?.Length > 200) search = search[..200];
        if (status.HasValue && !Enum.IsDefined(status.Value)) status = null;
        if (priority.HasValue && !Enum.IsDefined(priority.Value)) priority = null;

        var all = AccessibleEnquiries.AsNoTracking();
        var totals = await all.GroupBy(enquiry => enquiry.Status)
            .Select(group => new { Status = group.Key, Count = group.Count() }).ToListAsync();
        var filtered = all;
        if (!string.IsNullOrEmpty(search))
        {
            var reference = search.StartsWith("ENQ-", StringComparison.OrdinalIgnoreCase) ? search[4..] : search;
            int.TryParse(reference, out var referenceId);
            filtered = filtered.Where(enquiry => enquiry.Subject.Contains(search)
                || enquiry.Description.Contains(search) || enquiry.CustomerEnquiryId == referenceId
                || (IsAdmin && (enquiry.Customer.FullName.Contains(search) || enquiry.Customer.Email.Contains(search))));
        }
        if (status.HasValue) filtered = filtered.Where(enquiry => enquiry.Status == status.Value);
        if (priority.HasValue) filtered = filtered.Where(enquiry => enquiry.Priority == priority.Value);

        var count = await filtered.CountAsync();
        const int pageSize = 10;
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)count / pageSize)));
        return View(new EnquiryListViewModel
        {
            Search = search, Status = status, Priority = priority, IsAdmin = IsAdmin,
            Page = page, PageSize = pageSize, TotalFiltered = count,
            Total = totals.Sum(item => item.Count),
            Open = totals.Where(item => item.Status == EnquiryStatus.Open).Sum(item => item.Count),
            InProgress = totals.Where(item => item.Status == EnquiryStatus.InProgress).Sum(item => item.Count),
            Resolved = totals.Where(item => item.Status == EnquiryStatus.Resolved).Sum(item => item.Count),
            Closed = totals.Where(item => item.Status == EnquiryStatus.Closed).Sum(item => item.Count),
            Enquiries = await filtered.Include(enquiry => enquiry.Customer)
                .OrderByDescending(enquiry => enquiry.UpdatedAtUtc).ThenByDescending(enquiry => enquiry.CustomerEnquiryId)
                .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync()
        });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public IActionResult Create() => View("Form", new EnquiryFormPageViewModel());

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(EnquiryFormModel form)
    {
        ValidateText(form);
        if (!ModelState.IsValid) return View("Form", new EnquiryFormPageViewModel { Form = form });

        var now = DateTime.UtcNow;
        var enquiry = new CustomerEnquiry
        {
            CreationKey = form.CreationKey,
            CustomerId = CurrentUserId, Subject = form.Subject.Trim(), Description = form.Description.Trim(),
            Category = form.Category, Priority = form.Priority, CreatedAtUtc = now, UpdatedAtUtc = now
        };
        db.CustomerEnquiries.Add(enquiry);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException exception) when (exception.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 })
        {
            var existing = await AccessibleEnquiries.AsNoTracking().SingleAsync(e => e.CustomerId == CurrentUserId && e.CreationKey == form.CreationKey);
            return RedirectToAction(nameof(Details), new { id = existing.CustomerEnquiryId });
        }
        catch (Exception exception) when (IsDatabaseError(exception))
        {
            LogSaveError(exception);
            return View("Form", new EnquiryFormPageViewModel { Form = form });
        }

        var adminIds = await db.Users.Where(user => user.Role == UserRole.Admin || user.Role == UserRole.SuperAdmin)
            .Select(user => user.Id).ToListAsync();
        await notifications.AddToUsersAsync(adminIds, NotificationType.Enquiry,
            "New customer enquiry", $"{enquiry.Reference}: {enquiry.Subject}",
            $"enquiry:new:{enquiry.CustomerEnquiryId}");
        await db.SaveChangesAsync();
        TempData["EnquirySuccess"] = $"Enquiry {enquiry.Reference} was submitted. Our support team can now review it.";
        return RedirectToAction(nameof(Details), new { id = enquiry.CustomerEnquiryId });
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var enquiry = await LoadDetailsAsync(id);
        return enquiry is null ? MissingEnquiry() : View(DetailsModel(enquiry));
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var enquiry = await AccessibleEnquiries.AsNoTracking().Include(item => item.Replies)
            .SingleOrDefaultAsync(item => item.CustomerEnquiryId == id);
        if (enquiry is null) return MissingEnquiry();
        if (!enquiry.CanEdit) return Feedback(id, "Only open enquiries with no replies can be edited.");
        return View("Form", new EnquiryFormPageViewModel
        {
            Id = id,
            Form = new EnquiryFormModel
            {
                Subject = enquiry.Subject, Description = enquiry.Description, Category = enquiry.Category,
                Priority = enquiry.Priority, RowVersion = Convert.ToBase64String(enquiry.RowVersion)
            }
        });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, EnquiryFormModel form)
    {
        var enquiry = await AccessibleEnquiries.Include(item => item.Replies)
            .SingleOrDefaultAsync(item => item.CustomerEnquiryId == id);
        if (enquiry is null) return MissingEnquiry();
        if (!enquiry.CanEdit) return Feedback(id, "This enquiry has changed and can no longer be edited. You can add a reply instead.");

        ValidateText(form);
        CheckVersion(enquiry, form.RowVersion);
        if (!ModelState.IsValid) return View("Form", new EnquiryFormPageViewModel { Id = id, Form = form });
        enquiry.Subject = form.Subject.Trim();
        enquiry.Description = form.Description.Trim();
        enquiry.Category = form.Category;
        enquiry.Priority = form.Priority;
        enquiry.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException exception)
        {
            logger.LogWarning(exception, "Concurrent edit of enquiry {EnquiryId}", id);
            ModelState.AddModelError("", "This enquiry changed while you were editing. Copy your text, reload the page, and try again.");
            return View("Form", new EnquiryFormPageViewModel { Id = id, Form = form });
        }
        catch (Exception exception) when (IsDatabaseError(exception))
        {
            LogSaveError(exception);
            return View("Form", new EnquiryFormPageViewModel { Id = id, Form = form });
        }
        TempData["EnquirySuccess"] = "Your enquiry was updated.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reply(int id, EnquiryReplyForm form)
    {
        var enquiry = await LoadDetailsAsync(id);
        if (enquiry is null) return MissingEnquiry();
        form.Content ??= "";
        if (enquiry.Status == EnquiryStatus.Closed)
        {
            ModelState.AddModelError("", "Reopen this enquiry before adding a reply. Your unsent reply is shown below.");
            return View("Details", DetailsModel(enquiry, form));
        }
        if (string.IsNullOrWhiteSpace(form.Content)) ModelState.AddModelError(nameof(form.Content), "Enter a reply.");
        CheckVersion(enquiry, form.RowVersion);
        if (!ModelState.IsValid) return View("Details", DetailsModel(enquiry, form));

        var originalStatus = enquiry.Status;
        var originalUpdatedAt = enquiry.UpdatedAtUtc;
        var reply = new EnquiryReply
        {
            Enquiry = enquiry, AuthorId = CurrentUserId, Content = form.Content.Trim(),
            IsStaffReply = IsAdmin, CreatedAtUtc = DateTime.UtcNow
        };
        db.EnquiryReplies.Add(reply);
        enquiry.UpdatedAtUtc = DateTime.UtcNow;
        // A follow-up needs attention again; an active admin response starts work.
        if (!IsAdmin && enquiry.Status == EnquiryStatus.Resolved) enquiry.Status = EnquiryStatus.Open;
        else if (IsAdmin && enquiry.Status == EnquiryStatus.Open) enquiry.Status = EnquiryStatus.InProgress;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException exception)
        {
            logger.LogWarning(exception, "Concurrent reply to enquiry {EnquiryId}", id);
            ModelState.AddModelError("", "This conversation changed. Copy your reply, reload the page, and try again.");
            db.ChangeTracker.Clear();
            var current = await LoadDetailsAsync(id);
            return current is null ? MissingEnquiry() : View("Details", DetailsModel(current, form));
        }
        catch (Exception exception) when (IsDatabaseError(exception))
        {
            LogSaveError(exception);
            enquiry.Replies.Remove(reply);
            enquiry.Status = originalStatus;
            enquiry.UpdatedAtUtc = originalUpdatedAt;
            db.ChangeTracker.Clear();
            return View("Details", DetailsModel(enquiry, form));
        }
        TempData["EnquirySuccess"] = "Your reply was added to the conversation.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> UpdateStatus(int id, EnquiryStatusForm form)
    {
        var enquiry = await AccessibleEnquiries.SingleOrDefaultAsync(item => item.CustomerEnquiryId == id);
        if (enquiry is null) return MissingEnquiry();
        if (!IsAdmin && !(form.Status == EnquiryStatus.Closed && enquiry.Status != EnquiryStatus.Closed)
            && !(form.Status == EnquiryStatus.Open && enquiry.Status is EnquiryStatus.Closed or EnquiryStatus.Resolved))
        {
            return Feedback(id, "You can close your enquiry or reopen a resolved or closed enquiry.");
        }
        CheckVersion(enquiry, form.RowVersion);
        if (!ModelState.IsValid) return Feedback(id, "The status could not be updated. Reload the enquiry and choose a valid status.");
        if (enquiry.Status == form.Status)
        {
            TempData["EnquirySuccess"] = $"This enquiry is already {form.Status.Label().ToLowerInvariant()}.";
            return RedirectToAction(nameof(Details), new { id });
        }
        enquiry.Status = form.Status;
        enquiry.UpdatedAtUtc = DateTime.UtcNow;
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Feedback(id, "This enquiry changed. Review its latest status and try again.");
        }
        catch (Exception exception) when (IsDatabaseError(exception))
        {
            logger.LogError(exception, "Could not update enquiry {EnquiryId}", id);
            return Feedback(id, "The status could not be saved. Please try again.");
        }
        TempData["EnquirySuccess"] = $"Enquiry status updated to {form.Status.Label().ToLowerInvariant()}.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpGet]
    public async Task<IActionResult> Delete(int id)
    {
        var enquiry = await LoadDetailsAsync(id);
        if (enquiry is null) return MissingEnquiry();
        return enquiry.CanEdit ? View(DetailsModel(enquiry)) : Feedback(id, "Only open enquiries with no replies can be deleted. You can close this enquiry instead.");
    }

    [Authorize(Roles = nameof(UserRole.Customer))]
    [HttpPost, ActionName(nameof(Delete)), ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteConfirmed(int id, string? rowVersion)
    {
        var enquiry = await LoadDetailsAsync(id);
        if (enquiry is null) return MissingEnquiry();
        if (!enquiry.CanEdit) return Feedback(id, "This enquiry can no longer be deleted. You can close it instead.");
        CheckVersion(enquiry, rowVersion);
        if (!ModelState.IsValid) return Feedback(id, "This enquiry changed. Review it before trying to delete it again.");
        db.CustomerEnquiries.Remove(enquiry);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Feedback(id, "This enquiry changed and was not deleted. Review it and try again.");
        }
        catch (Exception exception) when (IsDatabaseError(exception))
        {
            logger.LogError(exception, "Could not delete enquiry {EnquiryId}", id);
            return Feedback(id, "The enquiry could not be deleted. Please try again.");
        }
        TempData["EnquirySuccess"] = $"Enquiry {enquiry.Reference} was deleted.";
        return RedirectToAction(nameof(Index));
    }

    private Task<CustomerEnquiry?> LoadDetailsAsync(int id) => AccessibleEnquiries
        .Include(enquiry => enquiry.Customer).Include(enquiry => enquiry.Replies.OrderBy(reply => reply.CreatedAtUtc).ThenBy(reply => reply.EnquiryReplyId))
        .ThenInclude(reply => reply.Author).SingleOrDefaultAsync(enquiry => enquiry.CustomerEnquiryId == id);

    private EnquiryDetailsViewModel DetailsModel(CustomerEnquiry enquiry, EnquiryReplyForm? reply = null) => new()
    {
        Enquiry = enquiry, IsAdmin = IsAdmin,
        Reply = reply ?? new EnquiryReplyForm { RowVersion = Convert.ToBase64String(enquiry.RowVersion) }
    };

    private void ValidateText(EnquiryFormModel form)
    {
        form.Subject ??= "";
        form.Description ??= "";
        if (ModelState.TryGetValue(nameof(form.Category), out var categoryState) && categoryState.Errors.Count > 0)
        {
            categoryState.Errors.Clear();
            categoryState.Errors.Add("Choose a valid category.");
        }
        if (ModelState.TryGetValue(nameof(form.Priority), out var priorityState) && priorityState.Errors.Count > 0)
        {
            priorityState.Errors.Clear();
            priorityState.Errors.Add("Choose a valid priority.");
        }
        if (string.IsNullOrWhiteSpace(form.Subject) || form.Subject.Trim().Length < 5)
            ModelState.AddModelError(nameof(form.Subject), "Enter a subject with at least 5 non-padding characters.");
        if (string.IsNullOrWhiteSpace(form.Description) || form.Description.Trim().Length < 10)
            ModelState.AddModelError(nameof(form.Description), "Describe your enquiry using at least 10 non-padding characters.");
    }

    private void CheckVersion(CustomerEnquiry enquiry, string? value)
    {
        var bytes = new byte[8];
        if (value is null || !Convert.TryFromBase64String(value, bytes, out var length)
            || length != 8 || !bytes.SequenceEqual(enquiry.RowVersion))
        {
            ModelState.AddModelError("", "This enquiry changed or the form has expired. Reload the page before trying again.");
            return;
        }
        db.Entry(enquiry).Property(item => item.RowVersion).OriginalValue = bytes;
    }

    private IActionResult MissingEnquiry()
    {
        Response.StatusCode = StatusCodes.Status404NotFound;
        ViewData["EnquiryErrorTitle"] = "Enquiry unavailable";
        ViewData["EnquiryError"] = "This enquiry could not be found or is not available to your account.";
        return View("Error");
    }

    private IActionResult Feedback(int id, string message)
    {
        TempData["EnquiryError"] = message;
        return RedirectToAction(nameof(Details), new { id });
    }

    private static bool IsDatabaseError(Exception exception) => EnquiryErrorFilter.IsDatabaseError(exception);

    private void LogSaveError(Exception exception)
    {
        logger.LogError(exception, "Could not save customer enquiry for user {UserId}", CurrentUserId);
        ModelState.AddModelError("", "Your changes could not be saved. Your text is still here; please try again.");
    }

}
