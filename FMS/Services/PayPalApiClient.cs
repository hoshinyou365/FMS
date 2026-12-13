using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace FMS.Services;

public sealed record PayPalOrderResult(string OrderId, string Status);
public sealed record PayPalCaptureResult(string OrderId, string CaptureId, decimal Amount, string Currency, string Status);
public sealed record PayPalPayoutResult(string BatchId, string? ItemId, string Status);

/// <summary>
/// Small server-side PayPal REST client. Client secrets and access tokens never reach the browser.
/// </summary>
public sealed class PayPalApiClient(HttpClient httpClient, IOptions<PayPalOptions> options)
{
    private readonly PayPalOptions _options = options.Value;
    private string? _accessToken;
    private DateTimeOffset _accessTokenExpiresAt;

    public bool IsConfigured => _options.IsConfigured;
    public string ClientId => _options.ClientId;
    public string Currency => _options.Currency;

    public async Task<PayPalOrderResult> CreateOrderAsync(
        int paymentId,
        int attemptNumber,
        decimal amount,
        string description,
        CancellationToken token = default)
    {
        var body = new
        {
            intent = "CAPTURE",
            purchase_units = new[]
            {
                new
                {
                    reference_id = $"FMS-{paymentId}",
                    custom_id = paymentId.ToString(CultureInfo.InvariantCulture),
                    description = description.Length > 120 ? description[..120] : description,
                    amount = new
                    {
                        currency_code = _options.Currency,
                        value = amount.ToString("0.00", CultureInfo.InvariantCulture)
                    }
                }
            }
        };

        using var response = await SendJsonAsync(
            HttpMethod.Post,
            "/v2/checkout/orders",
            body,
            $"fms-order-{paymentId}-{attemptNumber}",
            token);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var root = document.RootElement;
        return new PayPalOrderResult(GetString(root, "id") ?? throw new InvalidOperationException("PayPal did not return an order ID."),
            GetString(root, "status") ?? "CREATED");
    }

    public async Task<PayPalCaptureResult> CaptureOrderAsync(
        string orderId,
        int paymentId,
        decimal expectedAmount,
        CancellationToken token = default)
    {
        using var orderResponse = await SendJsonAsync(HttpMethod.Get, $"/v2/checkout/orders/{Uri.EscapeDataString(orderId)}", null, null, token);
        using var orderDocument = JsonDocument.Parse(await orderResponse.Content.ReadAsStringAsync(token));
        var order = orderDocument.RootElement;
        ValidateOrderReference(order, paymentId, expectedAmount);

        var orderStatus = GetString(order, "status");
        JsonDocument? captureDocument = null;
        try
        {
            JsonElement capturedRoot;
            if (string.Equals(orderStatus, "COMPLETED", StringComparison.OrdinalIgnoreCase))
            {
                capturedRoot = order;
                return ReadCapture(orderId, capturedRoot, expectedAmount);
            }

            if (!string.Equals(orderStatus, "APPROVED", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The PayPal order has not been approved by the customer.");

            using var captureResponse = await SendJsonAsync(
                HttpMethod.Post,
                $"/v2/checkout/orders/{Uri.EscapeDataString(orderId)}/capture",
                new { },
                $"fms-capture-{paymentId}",
                token);
            captureDocument = JsonDocument.Parse(await captureResponse.Content.ReadAsStringAsync(token));
            capturedRoot = captureDocument.RootElement;
            var result = ReadCapture(orderId, capturedRoot, expectedAmount);
            if (!string.Equals(result.Status, "COMPLETED", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("PayPal has not confirmed that the capture is completed.");
            return result;
        }
        finally
        {
            captureDocument?.Dispose();
        }
    }

    public async Task<PayPalPayoutResult> CreatePayoutAsync(
        string senderBatchId,
        int paymentId,
        string receiverEmail,
        decimal amount,
        string currency,
        CancellationToken token = default)
    {
        var body = new
        {
            sender_batch_header = new
            {
                sender_batch_id = senderBatchId,
                email_subject = "Your FMS freelancer project earnings are on the way",
                email_message = "FMS has sent your approved project earnings to your PayPal account."
            },
            items = new[]
            {
                new
                {
                    recipient_type = "EMAIL",
                    receiver = receiverEmail,
                    sender_item_id = $"FMS-PAYMENT-{paymentId}",
                    note = "Freelance project earnings from FMS",
                    amount = new
                    {
                        currency,
                        value = amount.ToString("0.00", CultureInfo.InvariantCulture)
                    }
                }
            }
        };

        using var response = await SendJsonAsync(
            HttpMethod.Post,
            "/v1/payments/payouts",
            body,
            senderBatchId,
            token);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var root = document.RootElement;
        var header = root.TryGetProperty("batch_header", out var batchHeader) ? batchHeader : default;
        var items = root.TryGetProperty("items", out var payoutItems) && payoutItems.ValueKind == JsonValueKind.Array
            ? payoutItems
            : default;
        var itemId = items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            ? GetNestedString(items[0], "payout_item", "payout_item_id") ?? GetString(items[0], "payout_item_id")
            : null;
        var itemStatus = items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            ? GetString(items[0], "transaction_status") ?? GetNestedString(items[0], "payout_item", "transaction_status")
            : null;
        var batchStatus = GetString(header, "batch_status") ?? "PENDING";
        // A batch can be SUCCESS while an individual item is still unclaimed or held.
        // If PayPal has not returned the item status yet, keep it pending rather than
        // incorrectly recording that the recipient received the funds.
        var payoutStatus = itemStatus ?? (string.Equals(batchStatus, "SUCCESS", StringComparison.OrdinalIgnoreCase)
            ? "PENDING"
            : batchStatus);
        return new PayPalPayoutResult(
            GetString(header, "payout_batch_id") ?? throw new InvalidOperationException("PayPal did not return a payout batch ID."),
            itemId,
            payoutStatus);
    }

    public async Task<PayPalPayoutResult> GetPayoutAsync(string batchId, CancellationToken token = default)
    {
        using var response = await SendJsonAsync(HttpMethod.Get,
            $"/v1/payments/payouts/{Uri.EscapeDataString(batchId)}", null, null, token);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var root = document.RootElement;
        var header = root.TryGetProperty("batch_header", out var batchHeader) ? batchHeader : default;
        var items = root.TryGetProperty("items", out var payoutItems) && payoutItems.ValueKind == JsonValueKind.Array
            ? payoutItems : default;
        var itemId = items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            ? GetNestedString(items[0], "payout_item", "payout_item_id") ?? GetString(items[0], "payout_item_id")
            : null;
        var itemStatus = items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0
            ? GetString(items[0], "transaction_status") ?? GetNestedString(items[0], "payout_item", "transaction_status")
            : null;
        var batchStatus = GetString(header, "batch_status") ?? "PENDING";
        // Use the item transaction status where available. A successful batch is not
        // enough by itself to prove that this freelancer's individual payout succeeded.
        var payoutStatus = itemStatus ?? (string.Equals(batchStatus, "SUCCESS", StringComparison.OrdinalIgnoreCase)
            ? "PENDING"
            : batchStatus);
        return new PayPalPayoutResult(
            GetString(header, "payout_batch_id") ?? batchId,
            itemId,
            payoutStatus);
    }

    public async Task<bool> VerifyWebhookAsync(
        JsonElement webhookEvent,
        IHeaderDictionary headers,
        CancellationToken token = default)
    {
        if (!IsConfigured || string.IsNullOrWhiteSpace(_options.WebhookId))
            return false;

        var payload = new
        {
            transmission_id = Header(headers, "PAYPAL-TRANSMISSION-ID"),
            transmission_time = Header(headers, "PAYPAL-TRANSMISSION-TIME"),
            cert_url = Header(headers, "PAYPAL-CERT-URL"),
            auth_algo = Header(headers, "PAYPAL-AUTH-ALGO"),
            transmission_sig = Header(headers, "PAYPAL-TRANSMISSION-SIG"),
            webhook_id = _options.WebhookId,
            webhook_event = webhookEvent
        };

        using var response = await SendJsonAsync(HttpMethod.Post, "/v1/notifications/verify-webhook-signature", payload, null, token);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        return string.Equals(GetString(document.RootElement, "verification_status"), "SUCCESS", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<HttpResponseMessage> SendJsonAsync(
        HttpMethod method,
        string path,
        object? body,
        string? requestId,
        CancellationToken token)
    {
        var accessToken = await GetAccessTokenAsync(token);
        using var request = new HttpRequestMessage(method, _options.ApiBaseUrl + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(requestId))
            request.Headers.TryAddWithoutValidation("PayPal-Request-Id", requestId);
        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }

        var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (!response.IsSuccessStatusCode)
        {
            var responseText = await response.Content.ReadAsStringAsync(token);
            response.Dispose();
            // Do not expose credentials or raw gateway responses to the browser.
            throw new HttpRequestException($"PayPal API request failed with HTTP {(int)response.StatusCode}: {ExtractPayPalError(responseText)}");
        }
        return response;
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken token)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("PayPal is not configured. Add PayPal Sandbox credentials in user-secrets.");
        if (!string.IsNullOrWhiteSpace(_accessToken) && _accessTokenExpiresAt > DateTimeOffset.UtcNow.AddMinutes(1))
            return _accessToken;

        using var request = new HttpRequestMessage(HttpMethod.Post, _options.ApiBaseUrl + "/v1/oauth2/token");
        var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.ClientId}:{_options.ClientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        request.Content = new StringContent("grant_type=client_credentials", Encoding.UTF8, "application/x-www-form-urlencoded");
        using var response = await httpClient.SendAsync(request, token);
        var responseText = await response.Content.ReadAsStringAsync(token);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"PayPal authentication failed with HTTP {(int)response.StatusCode}: {ExtractPayPalError(responseText)}");

        using var document = JsonDocument.Parse(responseText);
        _accessToken = GetString(document.RootElement, "access_token")
            ?? throw new InvalidOperationException("PayPal did not return an access token.");
        var expiresIn = document.RootElement.TryGetProperty("expires_in", out var expires) && expires.TryGetInt32(out var seconds)
            ? seconds : 300;
        _accessTokenExpiresAt = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn));
        return _accessToken;
    }

    private PayPalCaptureResult ReadCapture(string orderId, JsonElement root, decimal expectedAmount)
    {
        var purchaseUnits = root.TryGetProperty("purchase_units", out var units) && units.ValueKind == JsonValueKind.Array
            ? units : default;
        if (purchaseUnits.ValueKind != JsonValueKind.Array || purchaseUnits.GetArrayLength() == 0)
            throw new InvalidOperationException("PayPal did not return purchase details for the captured order.");

        var unit = purchaseUnits[0];
        if (!unit.TryGetProperty("payments", out var payments)
            || !payments.TryGetProperty("captures", out var captures)
            || captures.ValueKind != JsonValueKind.Array
            || captures.GetArrayLength() == 0)
            throw new InvalidOperationException("PayPal did not return a capture record.");

        var capture = captures[0];
        var amountElement = capture.TryGetProperty("amount", out var amount) ? amount : default;
        var currency = GetString(amountElement, "currency_code") ?? "";
        var valueText = GetString(amountElement, "value") ?? "0";
        if (!decimal.TryParse(valueText, NumberStyles.Number, CultureInfo.InvariantCulture, out var capturedAmount)
            || capturedAmount != expectedAmount)
            throw new InvalidOperationException("The PayPal captured amount does not match the FMS project amount.");
        if (!string.Equals(currency, _options.Currency, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The PayPal capture currency does not match the FMS currency (MYR).");

        return new PayPalCaptureResult(orderId,
            GetString(capture, "id") ?? throw new InvalidOperationException("PayPal did not return a capture ID."),
            capturedAmount,
            currency,
            GetString(capture, "status") ?? "UNKNOWN");
    }

    private void ValidateOrderReference(JsonElement order, int paymentId, decimal expectedAmount)
    {
        if (!order.TryGetProperty("purchase_units", out var units) || units.ValueKind != JsonValueKind.Array || units.GetArrayLength() == 0)
            throw new InvalidOperationException("PayPal order is missing purchase details.");
        var unit = units[0];
        var customId = GetString(unit, "custom_id");
        var referenceId = GetString(unit, "reference_id");
        if (customId != paymentId.ToString(CultureInfo.InvariantCulture)
            || referenceId != $"FMS-{paymentId}")
            throw new InvalidOperationException("This PayPal order does not belong to the current FMS payment.");

        var amount = unit.TryGetProperty("amount", out var amountElement) ? amountElement : default;
        var currency = GetString(amount, "currency_code");
        var value = GetString(amount, "value");
        if (!string.Equals(currency, _options.Currency, StringComparison.OrdinalIgnoreCase)
            || !decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
            || parsed != expectedAmount)
            throw new InvalidOperationException("The PayPal order amount or currency does not match the FMS payment.");
    }

    private static string? GetString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static string? GetNestedString(JsonElement element, string parent, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(parent, out var nested)) return null;
        return GetString(nested, property);
    }

    private static string Header(IHeaderDictionary headers, string key) =>
        headers.TryGetValue(key, out var value) ? value.ToString() : "";

    private static string ExtractPayPalError(string responseText)
    {
        try
        {
            using var document = JsonDocument.Parse(responseText);
            var message = GetString(document.RootElement, "message") ?? GetString(document.RootElement, "name");
            return string.IsNullOrWhiteSpace(message) ? "The request was rejected." : message[..Math.Min(message.Length, 180)];
        }
        catch
        {
            return "The request was rejected.";
        }
    }
}
