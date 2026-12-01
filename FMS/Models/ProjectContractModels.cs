using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class ProjectContractRevisionRequest
{
    public int ProjectContractId { get; set; }

    [Required, StringLength(2000, MinimumLength = 10)]
    public string Reason { get; set; } = "";
}

public sealed class ProjectContractRevisionForm
{
    public int ProjectContractId { get; set; }

    [Required, StringLength(4000, MinimumLength = 10)]
    public string Addendum { get; set; } = "";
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
    public static string ToDisplayName(this ProjectContractStatus status) => status switch
    {
        ProjectContractStatus.PendingAcceptance => "Pending Acceptance",
        ProjectContractStatus.WaitingForClientAcceptance => "Waiting for Client Acceptance",
        ProjectContractStatus.WaitingForFreelancerAcceptance => "Waiting for Freelancer Acceptance",
        ProjectContractStatus.Active => "Active / Accepted",
        ProjectContractStatus.RevisionRequested => "Revision Requested",
        ProjectContractStatus.Cancelled => "Cancelled",
        ProjectContractStatus.Completed => "Completed",
        _ => status.ToString()
    };
}
