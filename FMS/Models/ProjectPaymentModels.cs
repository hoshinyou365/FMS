using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class ProjectPaymentPageViewModel
{
    public required JobRequest Job { get; init; }
    public required decimal AcceptedBidAmount { get; init; }
    public IReadOnlyList<ProjectPayment> Payments { get; init; } = [];
    public int? ContractId { get; set; }
    public PaymentMethod? AgreedMethod { get; set; }
    public bool CanRecord { get; set; }
    public bool UsesJobDetails { get; init; }
    public int? LatestProgressPercentage { get; init; }
}

public sealed class ProjectPaymentCheckoutModel
{
    public int? ContractId { get; set; }
    public int JobRequestId { get; set; }
    public int? ProjectMilestoneId { get; set; }

    [EnumDataType(typeof(ProjectPaymentPlan))]
    public ProjectPaymentPlan PaymentPlan { get; set; }

    [EnumDataType(typeof(PaymentMethod))]
    public PaymentMethod PaymentMethod { get; set; }

    [Required, StringLength(200)]
    public string TransactionReference { get; set; } = "";
}

public sealed class AdminProjectPaymentsViewModel
{
    public IReadOnlyList<ProjectPayment> PendingPayments { get; init; } = [];
}
