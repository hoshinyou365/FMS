using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class ProjectPaymentPageViewModel
{
    public required JobRequest Job { get; init; }
    public required decimal AcceptedBidAmount { get; init; }
    public IReadOnlyList<ProjectPayment> Payments { get; init; } = [];
    public decimal AmountDue { get; init; }
    public int? LatestProgressPercentage { get; init; }
    public required string PayPalClientId { get; init; }
    public string PayPalMode { get; init; } = "Sandbox";
    public required string CurrencyCode { get; init; }
    public required string? FreelancerPayPalEmail { get; init; }
    public bool PayPalConfigured { get; init; }
    public string? DuitNowQrImageUrl { get; init; }
    public bool DuitNowQrAvailable { get; init; }
    public bool HasPendingManualVerification { get; init; }
    public decimal PlatformCommissionPercent { get; init; } = 8m;
}

public sealed class AdminProjectPaymentsViewModel
{
    public IReadOnlyList<ProjectPayment> PendingPayments { get; init; } = [];
    public IReadOnlyList<ProjectPayment> PendingPayouts { get; init; } = [];
    public string? DuitNowQrImageUrl { get; init; }
    public bool HasPayoutConfiguration { get; init; }
}

public sealed class FreelancerWalletViewModel
{
    public string? PayPalPayoutEmail { get; init; }
    public string? DuitNowQrFileName { get; init; }
    public decimal GrossEarnings { get; init; }
    public decimal PlatformCommission { get; init; }
    public decimal NetEarnings { get; init; }
    public decimal PaidOut { get; init; }
    public decimal Processing { get; init; }
    public IReadOnlyList<ProjectPayment> Payments { get; init; } = [];
}

public sealed class PayPalPayoutEmailForm
{
    [Required, EmailAddress, StringLength(254)]
    public string PayPalPayoutEmail { get; set; } = "";
}

public sealed class DuitNowPaymentSubmissionModel
{
    [Range(1, int.MaxValue)]
    public int JobRequestId { get; set; }

    [Required, StringLength(200, MinimumLength = 4)]
    public string TransactionReference { get; set; } = "";

    [Required]
    public IFormFile? Receipt { get; set; }
}

public sealed class ManualPayoutCompletionModel
{
    [Range(1, int.MaxValue)]
    public int PaymentId { get; set; }

    [Required, StringLength(200, MinimumLength = 3)]
    public string TransactionReference { get; set; } = "";
}
