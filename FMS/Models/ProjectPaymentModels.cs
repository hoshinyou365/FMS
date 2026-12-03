using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class ProjectPaymentPageViewModel
{
    public required JobRequest Job { get; init; }
    public required decimal AcceptedBidAmount { get; init; }
    public IReadOnlyList<ProjectPayment> Payments { get; init; } = [];
    public decimal AmountDue { get; init; }
    public int? LatestProgressPercentage { get; init; }
}

public sealed class ProjectPaymentCheckoutModel : IValidatableObject
{
    public int JobRequestId { get; set; }
    public int? ProjectMilestoneId { get; set; }

    [EnumDataType(typeof(ProjectPaymentPlan))]
    public ProjectPaymentPlan PaymentPlan { get; set; }

    [EnumDataType(typeof(PaymentMethod))]
    public PaymentMethod PaymentMethod { get; set; }

    [Required, StringLength(200, MinimumLength = 3)]
    [RegularExpression(@"^(?=.*\S).+$", ErrorMessage = "Enter a valid transaction reference.")]
    public string TransactionReference { get; set; } = "";

    public bool ConfirmTransfer { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!ConfirmTransfer)
            yield return new ValidationResult(
                "Confirm that you completed the transfer before submitting the payment.",
                [nameof(ConfirmTransfer)]);
    }
}

public sealed class AdminProjectPaymentsViewModel
{
    public IReadOnlyList<ProjectPayment> PendingPayments { get; init; } = [];
}
