using System.ComponentModel.DataAnnotations;

namespace FMS.Models;

public sealed class PlatformCommission
{
    public long PlatformCommissionId { get; set; }
    public int ProjectPaymentId { get; set; }
    public int JobRequestId { get; set; }
    public int FreelancerId { get; set; }
    public decimal GrossAmount { get; set; }
    public decimal CommissionRate { get; set; } = 8m;
    public decimal CommissionAmount { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public ProjectPayment ProjectPayment { get; set; } = null!;
    public JobRequest JobRequest { get; set; } = null!;
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
}

public sealed class ServicePromotion
{
    public long ServicePromotionId { get; set; }
    public int ServiceId { get; set; }
    public int FreelancerId { get; set; }
    [MaxLength(40)] public required string PackageCode { get; set; }
    public decimal Amount { get; set; }
    public int DurationDays { get; set; }
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    [MaxLength(200)] public required string TransactionReference { get; set; }
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
    public int? VerifiedByAdminId { get; set; }
    public Service Service { get; set; } = null!;
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
}

public sealed class FreelancerSubscription
{
    public long FreelancerSubscriptionId { get; set; }
    public int FreelancerId { get; set; }
    [MaxLength(30)] public required string PlanCode { get; set; }
    public decimal Amount { get; set; }
    public int DurationDays { get; set; } = 30;
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Pending;
    [MaxLength(200)] public required string TransactionReference { get; set; }
    public DateTime SubmittedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime? VerifiedAtUtc { get; set; }
    public int? VerifiedByAdminId { get; set; }
    public FreelancerProfile FreelancerProfile { get; set; } = null!;
}

public sealed class MonetizationPageViewModel
{
    public IReadOnlyList<Service> Services { get; init; } = [];
    public IReadOnlyList<ServicePromotion> Promotions { get; init; } = [];
    public IReadOnlyList<FreelancerSubscription> Subscriptions { get; init; } = [];
    public FreelancerSubscription? CurrentSubscription { get; init; }
}

public sealed class AdminMonetizationViewModel
{
    public IReadOnlyList<ServicePromotion> PendingPromotions { get; init; } = [];
    public IReadOnlyList<FreelancerSubscription> PendingSubscriptions { get; init; } = [];
    public IReadOnlyList<PlatformCommission> Commissions { get; init; } = [];
    public decimal TotalCommission { get; init; }
}
