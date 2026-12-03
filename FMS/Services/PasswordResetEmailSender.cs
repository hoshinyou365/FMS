using System.Net;
using System.Net.Mail;
using Microsoft.Extensions.Options;

namespace FMS.Services;

public sealed class PasswordResetEmailOptions
{
    public const string SectionName = "PasswordResetEmail";

    public string SmtpHost { get; set; } = "";
    public int SmtpPort { get; set; } = 587;
    public string? SmtpUserName { get; set; }
    public string? SmtpPassword { get; set; }
    public bool EnableSsl { get; set; } = true;
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "FMS";
    public string PublicBaseUrl { get; set; } = "";
}

public sealed class PasswordResetEmailSender(IOptions<PasswordResetEmailOptions> options)
{
    private readonly PasswordResetEmailOptions settings = options.Value;

    public string? ConfigurationError
    {
        get
        {
            if (string.IsNullOrWhiteSpace(settings.SmtpHost)
                || settings.SmtpPort is < 1 or > 65535
                || string.IsNullOrWhiteSpace(settings.FromAddress)
                || string.IsNullOrWhiteSpace(settings.PublicBaseUrl))
            {
                return "Password reset email is not configured. Please contact support.";
            }

            if (string.IsNullOrWhiteSpace(settings.SmtpUserName)
                != string.IsNullOrWhiteSpace(settings.SmtpPassword))
            {
                return "Password reset email is not configured. Please contact support.";
            }

            try
            {
                _ = new MailAddress(settings.FromAddress);
            }
            catch (FormatException)
            {
                return "Password reset email is not configured. Please contact support.";
            }

            if (!Uri.TryCreate(settings.PublicBaseUrl, UriKind.Absolute, out var publicUri)
                || publicUri.Scheme is not ("http" or "https")
                || !string.IsNullOrEmpty(publicUri.UserInfo)
                || publicUri.AbsolutePath != "/"
                || !string.IsNullOrEmpty(publicUri.Query)
                || !string.IsNullOrEmpty(publicUri.Fragment))
            {
                return "Password reset email is not configured. Please contact support.";
            }

            return null;
        }
    }

    public string CreateResetUrl(string token)
    {
        return $"{settings.PublicBaseUrl.TrimEnd('/')}/Account/ResetPassword?token={Uri.EscapeDataString(token)}";
    }

    public async Task SendPasswordResetAsync(
        string recipientEmail,
        string recipientName,
        string resetUrl,
        CancellationToken cancellationToken)
    {
        using var message = new MailMessage
        {
            From = new MailAddress(settings.FromAddress, settings.FromName),
            Subject = "Reset your FMS password",
            Body = $"Hello {recipientName},\r\n\r\nUse this link within one hour to reset your FMS password:\r\n{resetUrl}\r\n\r\nIf you did not request this, you can ignore this email.",
            IsBodyHtml = false
        };
        message.To.Add(new MailAddress(recipientEmail));

        using var client = new SmtpClient(settings.SmtpHost, settings.SmtpPort)
        {
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 15000,
            UseDefaultCredentials = false
        };

        if (!string.IsNullOrWhiteSpace(settings.SmtpUserName))
        {
            client.Credentials = new NetworkCredential(
                settings.SmtpUserName,
                settings.SmtpPassword);
        }

        await client.SendMailAsync(message, cancellationToken);
    }
}
