using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class AccountAudit
{
    public long AccountAuditId { get; set; }
    public int ActorUserId { get; set; }
    public int TargetUserId { get; set; }
    public required string Action { get; set; }
    public UserRole PreviousRole { get; set; }
    public UserRole NewRole { get; set; }
    public AccountStatus PreviousStatus { get; set; }
    public AccountStatus NewStatus { get; set; }
    public required string Reason { get; set; }
    public DateTime OccurredAtUtc { get; set; }
    public User Actor { get; set; } = null!;
    public User Target { get; set; } = null!;
}

public sealed class AccountRoleChange
{
    [Required] public UserRole? Role { get; set; }
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    [Required, Range(0, long.MaxValue)] public long? ExpectedVersion { get; set; }
}

public sealed class AccountStatusChange
{
    [Required] public AccountStatus? Status { get; set; }
    [Required, StringLength(500, MinimumLength = 5)] public string Reason { get; set; } = "";
    [Required, Range(0, long.MaxValue)] public long? ExpectedVersion { get; set; }
}

public sealed class SuperAdminDashboard
{
    public string? Search { get; set; }
    public UserRole? Role { get; set; }
    public AccountStatus? Status { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; } = 20;
    public int TotalFiltered { get; set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalFiltered / PageSize));
    public int TotalAccounts { get; set; }
    public Dictionary<UserRole, int> RoleCounts { get; set; } = [];
    public Dictionary<AccountStatus, int> StatusCounts { get; set; } = [];
    public IReadOnlyList<User> Accounts { get; set; } = [];
}

public sealed class AccountAuditPage
{
    public string? Search { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; } = 20;
    public int TotalFiltered { get; set; }
    public int TotalPages => Math.Max(1, (int)Math.Ceiling((double)TotalFiltered / PageSize));
    public IReadOnlyList<AccountAudit> Entries { get; set; } = [];
}
