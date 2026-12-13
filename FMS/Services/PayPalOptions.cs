namespace FMS.Services;

public sealed class PayPalOptions
{
    public const string SectionName = "PayPal";

    public string Mode { get; set; } = "Sandbox";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string WebhookId { get; set; } = "";
    public string Currency { get; set; } = "MYR";
    public decimal PlatformCommissionPercent { get; set; } = 8m;

    public string ApiBaseUrl => string.Equals(Mode, "Live", StringComparison.OrdinalIgnoreCase)
        ? "https://api-m.paypal.com"
        : "https://api-m.sandbox.paypal.com";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret)
        && Uri.TryCreate(ApiBaseUrl, UriKind.Absolute, out _);
}
