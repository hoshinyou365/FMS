using System.Security.Claims;
using FMS.Models;
using FMS.Security;
using FMS.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FMS.Controllers;

[Authorize]
public sealed class ContractsController(DB db, NotificationService notifications) : Controller
{
    [Authorize(Roles = "Customer,Freelancer")]
    [HttpGet]
    public async Task<IActionResult> Index()
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        var isCustomer = User.IsInRole(nameof(UserRole.Customer));
        var query = isCustomer
            ? db.ProjectContracts.Where(contract => contract.ClientId == userId)
            : db.ProjectContracts.Where(contract => contract.FreelancerId == userId);
        var contracts = await query.AsNoTracking()
            .OrderByDescending(contract => contract.CreatedAtUtc)
            .ToListAsync();
        return View(contracts);
    }

    [HttpGet]
    public async Task<IActionResult> Details(int id)
    {
        var contract = await db.ProjectContracts.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ProjectContractId == id);
        if (contract is null)
            return NotFound();

        var isAdmin = User.IsAdministrator();
        if (!isAdmin && (!TryGetUserId(out var userId) || !IsParticipant(contract, userId)))
            return NotFound();

        var latestId = await LatestContractIdAsync(contract.JobRequestId);
        var isCurrent = latestId == contract.ProjectContractId;
        var history = await db.ProjectContracts.AsNoTracking()
            .Where(item => item.JobRequestId == contract.JobRequestId)
            .OrderByDescending(item => item.Version)
            .ToListAsync();
        var participantId = TryGetUserId(out var currentUserId) ? currentUserId : 0;
        var isClient = User.IsInRole(nameof(UserRole.Customer)) && contract.ClientId == participantId;
        var isFreelancer = User.IsInRole(nameof(UserRole.Freelancer)) && contract.FreelancerId == participantId;
        var canAccept = isCurrent
            && (contract.ContractStatus is ProjectContractStatus.PendingAcceptance
                or ProjectContractStatus.WaitingForClientAcceptance
                or ProjectContractStatus.WaitingForFreelancerAcceptance)
            && ((isClient && !contract.ClientAcceptedAtUtc.HasValue)
                || (isFreelancer && !contract.FreelancerAcceptedAtUtc.HasValue));
        var canRequestRevision = isCurrent && !isAdmin
            && (contract.ContractStatus is ProjectContractStatus.PendingAcceptance
                or ProjectContractStatus.WaitingForClientAcceptance
                or ProjectContractStatus.WaitingForFreelancerAcceptance
                or ProjectContractStatus.Active);
        var isRequester = participantId != 0 && contract.RevisionRequestedById == participantId;

        return View("Details", new ProjectContractDetailsViewModel
        {
            Contract = contract,
            History = history,
            IsAdministrator = isAdmin,
            CanAccept = canAccept,
            CanRequestRevision = canRequestRevision,
            CanCreateRevision = isCurrent && !isAdmin
                && contract.ContractStatus == ProjectContractStatus.RevisionRequested
                && contract.RevisionRequestedById != participantId
                && (isClient || isFreelancer),
            IsRevisionRequester = isRequester
        });
    }

    [Authorize(Policy = AccessControl.Administrators)]
    [HttpGet]
    public async Task<IActionResult> Admin()
    {
        var contracts = await db.ProjectContracts.AsNoTracking()
            .OrderByDescending(contract => contract.CreatedAtUtc)
            .Take(300)
            .ToListAsync();
        return View("Admin", contracts);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Accept(int id, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();

        await using var transaction = await ProjectWrite.ForContractAsync(db, id, token);
        var contract = await LoadCurrentParticipantContractAsync(id, userId, token);
        if (contract is null)
            return NotFound();

        var isClient = User.IsInRole(nameof(UserRole.Customer)) && contract.ClientId == userId;
        var isFreelancer = User.IsInRole(nameof(UserRole.Freelancer)) && contract.FreelancerId == userId;
        if ((!isClient && !isFreelancer)
            || contract.ContractStatus is not (ProjectContractStatus.PendingAcceptance
                or ProjectContractStatus.WaitingForClientAcceptance
                or ProjectContractStatus.WaitingForFreelancerAcceptance))
            return Conflict("This contract version is not awaiting acceptance.");

        if (isClient && contract.ClientAcceptedAtUtc.HasValue
            || isFreelancer && contract.FreelancerAcceptedAtUtc.HasValue)
            return Conflict("Your acceptance has already been recorded.");

        var now = DateTime.UtcNow;
        if (isClient)
            contract.ClientAcceptedAtUtc = now;
        else
            contract.FreelancerAcceptedAtUtc = now;

        var clientAccepted = contract.ClientAcceptedAtUtc.HasValue;
        var freelancerAccepted = contract.FreelancerAcceptedAtUtc.HasValue;
        contract.ContractStatus = clientAccepted && freelancerAccepted
            ? ProjectContractStatus.Active
            : isClient
                ? ProjectContractStatus.WaitingForFreelancerAcceptance
                : ProjectContractStatus.WaitingForClientAcceptance;

        // New contracts use the agreed full-project payment workflow. Existing explicit
        // per-milestone plans are preserved rather than silently overwritten.
        if (contract.ContractStatus == ProjectContractStatus.Active)
        {
            var job = await db.JobRequests.SingleOrDefaultAsync(item => item.JobRequestId == contract.JobRequestId, token);
            if (job is not null && !job.PaymentPlan.HasValue)
                job.PaymentPlan = ProjectPaymentPlan.FullProject;
        }

        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The contract changed while you were accepting it. Reload and try again.");
        }

        var otherPartyId = isClient ? contract.FreelancerId : contract.ClientId;
        var acceptedBy = isClient ? "The client" : "The freelancer";
        await notifications.AddAsync(
            otherPartyId,
            NotificationType.ProjectStatus,
            contract.ContractStatus == ProjectContractStatus.Active ? "Contract accepted by both parties" : "Contract acceptance recorded",
            contract.ContractStatus == ProjectContractStatus.Active
                ? $"Both parties accepted version {contract.Version} of the contract for “{contract.ProjectTitle}”. The project can now proceed."
                : $"{acceptedBy} accepted version {contract.Version} of the contract for “{contract.ProjectTitle}”. Please review and accept it.",
            $"contract:accepted:{contract.ProjectContractId}:{(isClient ? "client" : "freelancer")}",
            projectId: contract.JobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);

        TempData["ContractNotice"] = contract.ContractStatus == ProjectContractStatus.Active
            ? "Both parties have accepted the contract. The project is now active."
            : $"Your acceptance was recorded. The contract is waiting for the {(isClient ? "freelancer" : "client")} to accept.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RequestRevision(ProjectContractRevisionRequest model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        if (!ModelState.IsValid)
            return await Details(model.ProjectContractId);

        await using var transaction = await ProjectWrite.ForContractAsync(db, model.ProjectContractId, token);
        var contract = await LoadCurrentParticipantContractAsync(model.ProjectContractId, userId, token);
        if (contract is null)
            return NotFound();
        if (!IsParticipant(contract, userId))
            return NotFound();
        if (contract.ContractStatus is not (ProjectContractStatus.PendingAcceptance
            or ProjectContractStatus.WaitingForClientAcceptance
            or ProjectContractStatus.WaitingForFreelancerAcceptance
            or ProjectContractStatus.Active))
            return Conflict("This contract version cannot accept a revision request.");

        contract.ContractStatus = ProjectContractStatus.RevisionRequested;
        contract.RevisionRequestedById = userId;
        contract.RevisionRequest = model.Reason.Trim();
        try
        {
            await db.SaveChangesAsync(token);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict("The contract changed while you were requesting changes. Reload and try again.");
        }

        var otherPartyId = userId == contract.ClientId ? contract.FreelancerId : contract.ClientId;
        await notifications.AddAsync(
            otherPartyId,
            NotificationType.ProjectStatus,
            "Contract changes requested",
            $"Changes were requested for version {contract.Version} of the contract for “{contract.ProjectTitle}”.",
            $"contract:revision-requested:{contract.ProjectContractId}",
            projectId: contract.JobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);

        TempData["ContractNotice"] = "Your change request was sent. The other party must submit a revised version before it can be accepted.";
        return RedirectToAction(nameof(Details), new { id = contract.ProjectContractId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateRevision(ProjectContractRevisionForm model, CancellationToken token)
    {
        if (!TryGetUserId(out var userId))
            return Forbid();
        if (!ModelState.IsValid)
            return await Details(model.ProjectContractId);

        await using var transaction = await ProjectWrite.ForContractAsync(db, model.ProjectContractId, token);
        var current = await LoadCurrentParticipantContractAsync(model.ProjectContractId, userId, token);
        if (current is null)
            return NotFound();
        if (!IsParticipant(current, userId)
            || current.ContractStatus != ProjectContractStatus.RevisionRequested
            || current.RevisionRequestedById == userId)
            return Conflict("Only the other party can submit the requested contract revision.");
        if (model.DeadlineUtc.HasValue && model.DeadlineUtc.Value.Date < current.StartDateUtc.Date)
        {
            ModelState.AddModelError(nameof(model.DeadlineUtc), "The revised deadline cannot be before the project start date.");
            return await Details(model.ProjectContractId);
        }

        var nextVersion = await db.ProjectContracts
            .Where(contract => contract.JobRequestId == current.JobRequestId)
            .MaxAsync(contract => contract.Version, token) + 1;
        var revised = ProjectContractWorkflow.CreateRevision(current, nextVersion, userId, model.Addendum.Trim(), model);
        db.ProjectContracts.Add(revised);
        await db.SaveChangesAsync(token);

        await notifications.AddToUsersAsync(
            [current.ClientId, current.FreelancerId],
            NotificationType.ProjectStatus,
            "A revised contract is ready",
            $"Version {revised.Version} of the contract for “{revised.ProjectTitle}” is ready. The other party must review and confirm the updated terms.",
            $"contract:created:{revised.ProjectContractId}",
            projectId: revised.JobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);

        TempData["ContractNotice"] = $"Contract version {revised.Version} was created. Your approval is recorded; the other party must confirm the final version.";
        return RedirectToAction(nameof(Details), new { id = revised.ProjectContractId });
    }


    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RejectRevision(int id, CancellationToken token)
    {
        if (!TryGetUserId(out var userId)) return Forbid();
        await using var transaction = await ProjectWrite.ForContractAsync(db, id, token);
        var contract = await LoadCurrentParticipantContractAsync(id, userId, token);
        if (contract is null) return NotFound();
        if (contract.ContractStatus != ProjectContractStatus.RevisionRequested
            || contract.RevisionRequestedById == userId)
            return Conflict("Only the other party can reject this change request.");

        contract.ContractStatus = ProjectContractStatus.RevisionRejected;
        await db.SaveChangesAsync(token);
        var requesterId = contract.RevisionRequestedById ?? (userId == contract.ClientId ? contract.FreelancerId : contract.ClientId);
        await notifications.AddAsync(requesterId, NotificationType.ProjectStatus,
            "Contract change request rejected",
            $"The requested contract changes for “{contract.ProjectTitle}” were rejected. The current agreed version remains available where both parties had already accepted it.",
            $"contract:revision-rejected:{contract.ProjectContractId}", projectId: contract.JobRequestId);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        TempData["ContractNotice"] = "The change request was rejected and recorded in the contract history.";
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Download(int id, CancellationToken token)
    {
        var contract = await db.ProjectContracts.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ProjectContractId == id, token);
        if (contract is null)
            return NotFound();

        if (!User.IsAdministrator()
            && (!TryGetUserId(out var userId) || !IsParticipant(contract, userId)))
            return NotFound();

        var pdf = ProjectContractPdf.Generate(contract);
        return File(pdf, "application/pdf", $"FMS-Contract-{contract.ProjectContractId:000000}-v{contract.Version}.pdf");
    }

    private async Task<ProjectContract?> LoadCurrentParticipantContractAsync(
        int contractId,
        int userId,
        CancellationToken token)
    {
        var contract = await db.ProjectContracts
            .SingleOrDefaultAsync(item => item.ProjectContractId == contractId, token);
        if (contract is null || !IsParticipant(contract, userId))
            return null;

        return await LatestContractIdAsync(contract.JobRequestId, token) == contractId
            ? contract
            : null;
    }

    private Task<int> LatestContractIdAsync(int jobRequestId, CancellationToken token = default) =>
        db.ProjectContracts.AsNoTracking()
            .Where(contract => contract.JobRequestId == jobRequestId)
            .OrderByDescending(contract => contract.Version)
            .Select(contract => contract.ProjectContractId)
            .FirstAsync(token);

    private bool IsParticipant(ProjectContract contract, int userId) =>
        User.IsInRole(nameof(UserRole.Customer)) && contract.ClientId == userId
        || User.IsInRole(nameof(UserRole.Freelancer)) && contract.FreelancerId == userId;

    private bool TryGetUserId(out int userId) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);
}
