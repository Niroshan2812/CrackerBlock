using System.Net;
using System.Net.Mail;
using CrackerBlock.LicenseServer.Configuration;

namespace CrackerBlock.LicenseServer.Services;

public sealed class LicenseEmailService
{
    private readonly ServerOptions _options;
    private readonly ILogger<LicenseEmailService> _logger;

    public LicenseEmailService(ServerOptions options, ILogger<LicenseEmailService> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async Task SendLicenseIssuedEmailAsync(string recipientEmail, string licenseKey, string planName, DateTime? expiresAtUtc, int maxDevices)
    {
        if (string.IsNullOrWhiteSpace(_options.SmtpHost) || string.IsNullOrWhiteSpace(recipientEmail))
        {
            _logger.LogInformation("[Email] SMTP not configured. License {Prefix} issued for {Email} (no email sent in dev mode).",
                licenseKey.Length >= 7 ? licenseKey[..7] : licenseKey, recipientEmail);
            return;
        }

        try
        {
            var expiryLine = expiresAtUtc.HasValue
                ? $"Valid Until: {expiresAtUtc.Value:yyyy-MM-dd} (UTC)"
                : "Valid Until: Lifetime (Never Expires)";

            var body = $"""
                Thank you for purchasing CrackerBlock Guardian!

                Plan        : {planName}
                License Key : {licenseKey}
                Devices     : Up to {maxDevices} PC(s)
                {expiryLine}

                How to Activate:
                1. Open CrackerBlock Guardian on your Windows PC.
                2. Go to Settings & Defense -> License Activation (or enter on the trial screen).
                3. Paste your License Key and click Activate.

                Keep this email safe. You can transfer your license up to {_options.MaxDeviceTransfers} times if you reinstall Windows or upgrade your PC.
                """;

            using var client = new SmtpClient(_options.SmtpHost, _options.SmtpPort)
            {
                EnableSsl = true,
                Credentials = new NetworkCredential(_options.SmtpUsername, _options.SmtpPassword)
            };

            using var msg = new MailMessage
            {
                From = new MailAddress(_options.SmtpFromEmail, _options.SmtpFromName),
                Subject = $"Your CrackerBlock License Key ({planName})",
                Body = body,
                IsBodyHtml = false
            };
            msg.To.Add(recipientEmail.Trim());

            await client.SendMailAsync(msg);
            _logger.LogInformation("[Email] License delivery email sent to {Email}.", recipientEmail);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Email] Failed to send license email to {Email}.", recipientEmail);
        }
    }
}
