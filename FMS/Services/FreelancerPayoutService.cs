using FMS.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FMS.Services;

/// <summary>
/// Dispatches the freelancer's net earnings after the customer approves the completed project.
/// The customer capture and freelancer payout are separate PayPal transactions. ProjectPayment
/// is the payout ledger; a conditional update and stable sender batch ID prevent duplicate sends.
/// </summary>
public sealed class FreelancerPayoutService(
    DB db,
    PayPalApiClient paypal,
    IOptions<PayPalOptions> options,
    ILogger<FreelancerPayoutService> logger)
{
    /// <summary>
    /// Checks the existing PayPal payout batch without creating or retrying a payout.
    /// This keeps the wallet and admin screens in sync when PayPal completes a transfer
    /// after the original request or when a webhook was delayed or not delivered.
    /// </summary>
    public async Task RefreshExistingPayoutAsync(ProjectPayment payment, CancellationToken token = default)
    {
        if (!paypal.IsConfigured
            || string.IsNullOrWhiteSpace(payment.PayPalPayoutBatchId)
            || payment.PayoutStatus is not (PayoutStatus.Pending or PayoutStatus.Processing))
            return;

        try
        {
            var latest = await paypal.GetPayoutAsync(payment.PayPalPayoutBatchId, token);
            payment.PayPalPayoutItemId = latest.ItemId ?? payment.PayPalPayoutItemId;
            payment.PayoutStatus = MapStatus(latest.Status);

            if (payment.PayoutStatus == PayoutStatus.Paid)
            {
                payment.PayoutCompletedAtUtc ??= DateTime.UtcNow;
                payment.PayoutFailureReason = null;
            }
            else if (payment.PayoutStatus is PayoutStatus.Failed or PayoutStatus.Returned)
            {
                payment.PayoutFailureReason = "PayPal reports that this payout was not completed. Check the payout details before taking further action.";
            }

            await db.SaveChangesAsync(token);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
        {
            // Keep the last known status. A temporary PayPal/API issue must never mark a
            // payout as Paid or trigger a second payment.
            logger.LogWarning(exception, "Could not refresh PayPal payout status for project payment {ProjectPaymentId}.", payment.ProjectPaymentId);
        }
    }

    public async Task SubmitAsync(ProjectPayment payment, CancellationToken token = default)
    {
        if (payment.PaymentStatus != PaymentStatus.Successful)
            throw new InvalidOperationException("Only a captured and verified customer payment can be paid out.");

        if (payment.PayoutStatus == PayoutStatus.Paid)
            return;

        if ((payment.PayoutStatus is PayoutStatus.Processing or PayoutStatus.Pending)
            && payment.PayoutSubmittedAtUtc.HasValue)
        {
            await RefreshExistingPayoutAsync(payment, token);
            return;
        }

        var customerApproved = await db.JobRequests.AsNoTracking()
            .AnyAsync(job => job.JobRequestId == payment.JobRequestId && job.ProjectApprovedAtUtc.HasValue, token);
        if (!customerApproved)
        {
            payment.PayoutStatus = PayoutStatus.AwaitingApproval;
            payment.PayoutFailureReason = null;
            await db.SaveChangesAsync(token);
            return;
        }

        // Reconcile an existing batch before considering another send. If PayPal accepted a
        // request but the HTTP response was lost, this prevents a second payment being created.
        if (!string.IsNullOrWhiteSpace(payment.PayPalPayoutBatchId))
        {
            try
            {
                var existing = await paypal.GetPayoutAsync(payment.PayPalPayoutBatchId, token);
                payment.PayPalPayoutItemId = existing.ItemId ?? payment.PayPalPayoutItemId;
                payment.PayoutStatus = MapStatus(existing.Status);
                if (payment.PayoutStatus == PayoutStatus.Paid)
                {
                    payment.PayoutCompletedAtUtc ??= DateTime.UtcNow;
                    payment.PayoutFailureReason = null;
                }
                await db.SaveChangesAsync(token);
                if (payment.PayoutStatus is PayoutStatus.Paid or PayoutStatus.Processing or PayoutStatus.Pending)
                    return;

                // PayPal explicitly reported a denied/canceled/returned payout. A new batch is
                // permitted only after that final state has been checked successfully.
                payment.PayPalPayoutBatchId = null;
                payment.PayPalPayoutItemId = null;
                payment.PayPalSenderBatchId = null;
                await db.SaveChangesAsync(token);
            }
            catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
            {
                logger.LogWarning(exception, "Could not reconcile PayPal payout batch for project payment {ProjectPaymentId}.", payment.ProjectPaymentId);
                payment.PayoutFailureReason = "FMS could not verify the previous PayPal payout status. Please check PayPal before retrying.";
                await db.SaveChangesAsync(token);
                return;
            }
        }

        var receiverEmail = await db.FreelancerProfiles.AsNoTracking()
            .Where(profile => profile.FreelancerId == payment.FreelancerId)
            .Select(profile => profile.PayPalPayoutEmail)
            .SingleOrDefaultAsync(token);

        if (string.IsNullOrWhiteSpace(receiverEmail))
        {
            payment.PayoutStatus = PayoutStatus.AwaitingSetup;
            payment.PayoutFailureReason = "The freelancer must add a PayPal payout email in Wallet settings.";
            payment.PayPalReceiverEmail = null;
            await db.SaveChangesAsync(token);
            return;
        }

        if (!paypal.IsConfigured)
        {
            payment.PayoutStatus = PayoutStatus.Failed;
            payment.PayoutFailureReason = "PayPal Payouts is not configured. Check the Sandbox credentials and Payouts API access.";
            await db.SaveChangesAsync(token);
            return;
        }

        var currency = options.Value.Currency;
        var commissionPercent = options.Value.PlatformCommissionPercent;
        if (payment.FreelancerNetAmount is null or <= 0m)
        {
            payment.PayoutStatus = PayoutStatus.Failed;
            payment.PayoutFailureReason = "The freelancer net payout amount must be greater than zero.";
            await db.SaveChangesAsync(token);
            return;
        }
        if (commissionPercent is < 0m or > 100m || string.IsNullOrWhiteSpace(currency))
        {
            payment.PayoutStatus = PayoutStatus.Failed;
            payment.PayoutFailureReason = "The FMS payout currency or commission configuration is invalid.";
            await db.SaveChangesAsync(token);
            return;
        }

        var senderBatchId = payment.PayPalSenderBatchId
            ?? $"FMS{payment.ProjectPaymentId:D10}-{Guid.NewGuid():N}"[..26];
        var submittedAt = DateTime.UtcNow;

        // Atomically claim this payout. If a webhook and the browser capture callback run at
        // nearly the same time, only one request can win and call the Payouts API.
        var claimed = await db.ProjectPayments
            .Where(item => item.ProjectPaymentId == payment.ProjectPaymentId
                && item.PaymentStatus == PaymentStatus.Successful
                && (item.PayoutStatus == null
                    || item.PayoutStatus == PayoutStatus.AwaitingSetup
                    || item.PayoutStatus == PayoutStatus.AwaitingApproval
                    || item.PayoutStatus == PayoutStatus.Failed
                    || item.PayoutStatus == PayoutStatus.Returned))
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.PayoutMethod, (FreelancerPayoutMethod?)FreelancerPayoutMethod.PayPal)
                .SetProperty(item => item.PayoutStatus, (PayoutStatus?)PayoutStatus.Pending)
                .SetProperty(item => item.PayoutSubmittedAtUtc, (DateTime?)submittedAt)
                .SetProperty(item => item.PayPalSenderBatchId, senderBatchId)
                .SetProperty(item => item.PayPalReceiverEmail, receiverEmail.Trim())
                .SetProperty(item => item.CurrencyCode, currency)
                .SetProperty(item => item.PayoutFailureReason, (string?)null), token);

        if (claimed == 0) return;

        payment.PayoutMethod = FreelancerPayoutMethod.PayPal;
        payment.PayoutStatus = PayoutStatus.Pending;
        payment.PayoutSubmittedAtUtc = submittedAt;
        payment.PayPalSenderBatchId = senderBatchId;
        payment.PayPalReceiverEmail = receiverEmail.Trim();
        payment.CurrencyCode = currency;
        payment.PayoutFailureReason = null;

        try
        {
            var payout = await paypal.CreatePayoutAsync(
                senderBatchId,
                payment.ProjectPaymentId,
                payment.PayPalReceiverEmail,
                payment.FreelancerNetAmount ?? 0m,
                currency,
                token);

            payment.PayPalPayoutBatchId = payout.BatchId;
            payment.PayPalPayoutItemId = payout.ItemId;
            payment.PayoutStatus = MapStatus(payout.Status);
            if (payment.PayoutStatus == PayoutStatus.Paid)
                payment.PayoutCompletedAtUtc = DateTime.UtcNow;
            if (payment.PayoutStatus is PayoutStatus.Failed or PayoutStatus.Returned)
                payment.PayoutFailureReason = "PayPal did not complete this payout. Review the payout details in PayPal before retrying.";
            await db.SaveChangesAsync(token);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or TaskCanceledException or System.Text.Json.JsonException)
        {
            logger.LogWarning(exception,
                "PayPal payout submission failed for project payment {ProjectPaymentId}.", payment.ProjectPaymentId);
            payment.PayoutStatus = PayoutStatus.Failed;
            payment.PayoutFailureReason = "PayPal did not confirm the payout request. Check Payouts API access and retry from Wallet.";
            await db.SaveChangesAsync(token);
        }
    }

    private static PayoutStatus MapStatus(string status) => status.ToUpperInvariant() switch
    {
        "SUCCESS" or "SUCCEEDED" => PayoutStatus.Paid,
        "DENIED" or "CANCELED" or "FAILED" => PayoutStatus.Failed,
        "RETURNED" or "REFUNDED" or "REVERSED" => PayoutStatus.Returned,
        "PENDING" or "UNCLAIMED" or "BLOCKED" or "ONHOLD" or "HELD" => PayoutStatus.Processing,
        _ => PayoutStatus.Processing
    };
}
