using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class ProjectContractRevisionRequest
{
    [Range(1, int.MaxValue)]
    public int ProjectContractId { get; set; }

    [Required, StringLength(2000, MinimumLength = 10)]
    public string Reason { get; set; } = "";
}

public sealed class ProjectContractRevisionForm
{
    [Range(1, int.MaxValue)]
    public int ProjectContractId { get; set; }

    [Required, StringLength(4000, MinimumLength = 10)]
    public string Addendum { get; set; } = "";
    [Range(typeof(decimal), "0.01", "9999999999999999")]
    public decimal? AgreedAmount { get; set; }
    [DataType(DataType.Date)]
    public DateTime? DeadlineUtc { get; set; }
    [StringLength(4000)] public string? ScopeOfWork { get; set; }
    [StringLength(4000)] public string? ExpectedDeliverables { get; set; }
    [StringLength(2000)] public string? Requirements { get; set; }
    [StringLength(2000)] public string? ClientResponsibilities { get; set; }
    [StringLength(2000)] public string? FreelancerResponsibilities { get; set; }
    [StringLength(5000)] public string? TermsAndConditions { get; set; }
}

public sealed class ProjectContractDetailsViewModel
{
    public required ProjectContract Contract { get; init; }
    public IReadOnlyList<ProjectContract> History { get; init; } = [];
    public bool IsAdministrator { get; init; }
    public bool CanAccept { get; init; }
    public bool CanRequestRevision { get; init; }
    public bool CanCreateRevision { get; init; }
    public bool IsRevisionRequester { get; init; }
}

public static class ProjectContractStatusExtensions
{
    public static string ToHistoryDisplayName(this ProjectContract contract)
    {
        if (contract.ContractStatus == ProjectContractStatus.RevisionRequested)
            return "Pending change request";
        if (contract.ContractStatus == ProjectContractStatus.RevisionRejected)
            return "Rejected change request";
        if (!string.IsNullOrWhiteSpace(contract.Addendum))
        {
            return contract.ContractStatus is ProjectContractStatus.Active or ProjectContractStatus.Completed
                ? "Accepted revised version"
                : "Edited · awaiting acceptance";
        }
        return contract.ContractStatus.ToDisplayName();
    }

    public static string ToDisplayName(this ProjectContractStatus status) => status switch
    {
        ProjectContractStatus.PendingAcceptance => "Pending Acceptance",
        ProjectContractStatus.WaitingForClientAcceptance => "Waiting for Client Acceptance",
        ProjectContractStatus.WaitingForFreelancerAcceptance => "Waiting for Freelancer Acceptance",
        ProjectContractStatus.Active => "Active / Accepted",
        ProjectContractStatus.RevisionRequested => "Revision Requested",
        ProjectContractStatus.Cancelled => "Cancelled",
        ProjectContractStatus.Completed => "Completed",
        ProjectContractStatus.RevisionRejected => "Revision Rejected",
        _ => status.ToString()
    };
}
