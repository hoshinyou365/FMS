using FMS.Models;
using Microsoft.EntityFrameworkCore;

namespace FMS.Services;

public sealed record AccountChangeResult(int StatusCode, string Message)
{
    public bool Succeeded => StatusCode == StatusCodes.Status200OK;
}

public sealed class AccountAdministrationService(DB db)
{
    // Every role/status writer takes the same transaction-owned SQL Server lock, including
    // ordinary admins. Re-read the actor after taking it: a concurrent demotion must win.
    public static async Task AcquireLockAsync(DB context, CancellationToken token = default)
    {
        await context.Database.ExecuteSqlRawAsync("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = N'FMS.AccountAdministration',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 10000;
            IF @result < 0 THROW 51000, 'Account administration is busy. Please retry.', 1;
            """, token);
    }

    public async Task<AccountChangeResult> ChangeAsync(int actorId, int targetId, UserRole? role,
        AccountStatus? status, string reason, long expectedVersion, CancellationToken token = default)
    {
        reason = reason?.Trim() ?? "";
        if (reason.Length is < 5 or > 500 || expectedVersion < 0
            || (role.HasValue == status.HasValue) || (role.HasValue && !Enum.IsDefined(role.Value))
            || (status.HasValue && !Enum.IsDefined(status.Value)))
            return new(400, "Choose a valid change and provide a reason of 5 to 500 characters.");

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        await AcquireLockAsync(db, token);
        var actor = await db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.Id == actorId, token);
        if (actor is null || actor.AccountStatus != AccountStatus.Active
            || actor.Role is not (UserRole.Admin or UserRole.SuperAdmin))
            return new(403, "Your account no longer has permission to manage accounts.");

        var target = await db.Users.SingleOrDefaultAsync(user => user.Id == targetId, token);
        if (target is null) return new(404, "Account not found.");
        if (actor.Role != UserRole.SuperAdmin && (status.HasValue
            || target.Role is not (UserRole.Customer or UserRole.Freelancer)
            || role is not (UserRole.Customer or UserRole.Freelancer)))
            return new(403, "Only SuperAdmin can manage privileged roles or account status.");
        if (target.AuthorizationVersion != expectedVersion)
            return new(409, "This account changed. Reload the account before trying again.");

        var nextRole = role ?? target.Role;
        var nextStatus = status ?? target.AccountStatus;
        if (nextRole == target.Role && nextStatus == target.AccountStatus)
            return new(400, "Choose a different role or account status.");

        if (target.Role == UserRole.SuperAdmin && target.AccountStatus == AccountStatus.Active
            && (nextRole != UserRole.SuperAdmin || nextStatus != AccountStatus.Active)
            && await db.Users.CountAsync(user => user.Role == UserRole.SuperAdmin && user.AccountStatus == AccountStatus.Active, token) <= 1)
            return new(409, "The last active SuperAdmin must remain active with the SuperAdmin role.");
        if (actorId == targetId && (role.HasValue || nextStatus == AccountStatus.Suspended))
            return new(400, "You cannot change your own role or suspend your own account.");

        var audit = new AccountAudit
        {
            ActorUserId = actorId, TargetUserId = targetId,
            Action = role.HasValue ? "RoleChanged" : "StatusChanged",
            PreviousRole = target.Role, NewRole = nextRole,
            PreviousStatus = target.AccountStatus, NewStatus = nextStatus,
            Reason = reason, OccurredAtUtc = DateTime.UtcNow
        };
        // Retain every existing profile and its history. Add only a missing destination profile.
        if (nextRole == UserRole.Customer && !await db.CustomerProfiles.AnyAsync(profile => profile.CustomerId == targetId, token))
            db.CustomerProfiles.Add(new CustomerProfile { CustomerId = targetId });
        if (nextRole == UserRole.Freelancer && !await db.FreelancerProfiles.AnyAsync(profile => profile.FreelancerId == targetId, token))
            db.FreelancerProfiles.Add(new FreelancerProfile { FreelancerId = targetId });

        target.Role = nextRole;
        target.AccountStatus = nextStatus;
        target.AuthorizationVersion = checked(target.AuthorizationVersion + 1);
        db.AccountAudits.Add(audit);
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return new(200, "Account updated. Existing sessions for this account have been revoked.");
    }
}
