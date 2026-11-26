using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using SecureSocketOptions = MailKit.Security.SecureSocketOptions;
using Microsoft.Extensions.Options;
using MimeKit;
using Umbraco.Cms.Core.Configuration.Models;

namespace umbConsistec.Services;

/// <summary>
/// Sends the download mails directly via MailKit (instead of Umbraco's IEmailSender), so the login is
/// done explicitly: connect → STARTTLS → AUTH → MAIL FROM. Uses the Umbraco:CMS:Global:Smtp settings.
/// With ProtectedDownloads:SmtpProtocolLog = true the full SMTP dialogue (secrets redacted) is written
/// to umbraco/Logs/smtp-protocol-yyyyMMdd.txt for troubleshooting.
/// </summary>
public sealed class ProtectedDownloadMailSender(
    IOptionsMonitor<GlobalSettings> globalSettings,
    IOptions<ProtectedDownloadOptions> options,
    IWebHostEnvironment environment,
    ILogger<ProtectedDownloadMailSender> logger)
{
    private static readonly SemaphoreSlim ProtocolLogLock = new(1, 1);

    public bool IsConfigured =>
        globalSettings.CurrentValue.Smtp is { } smtp
        && !string.IsNullOrWhiteSpace(smtp.Host)
        && !string.IsNullOrWhiteSpace(smtp.From);

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        var smtp = globalSettings.CurrentValue.Smtp;
        if (smtp is null || string.IsNullOrWhiteSpace(smtp.Host) || string.IsNullOrWhiteSpace(smtp.From))
            throw new InvalidOperationException("SMTP is not configured (Umbraco:CMS:Global:Smtp Host/From).");

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(smtp.From));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        var security = Enum.TryParse<SecureSocketOptions>(smtp.SecureSocketOptions.ToString(), out var parsed)
            ? parsed : SecureSocketOptions.Auto;

        if (!options.Value.SmtpProtocolLog)
        {
            using var client = new SmtpClient();
            await SendAsync(client, smtp, security, message, cancellationToken);
            return;
        }

        // Serialise sends while logging, so several requests don't fight over the log file.
        await ProtocolLogLock.WaitAsync(cancellationToken);
        try
        {
            var directory = Path.Combine(environment.ContentRootPath, "umbraco", "Logs");
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, $"smtp-protocol-{DateTime.Now:yyyyMMdd}.txt");
            using var protocolLogger = new ProtocolLogger(file, append: true) { RedactSecrets = true, LogTimestamps = true };
            using var client = new SmtpClient(protocolLogger);
            await SendAsync(client, smtp, security, message, cancellationToken);
        }
        finally
        {
            ProtocolLogLock.Release();
        }
    }

    private async Task SendAsync(SmtpClient client, SmtpSettings smtp, SecureSocketOptions security,
        MimeMessage message, CancellationToken cancellationToken)
    {
        client.Timeout = 30_000;
        await client.ConnectAsync(smtp.Host, smtp.Port, security, cancellationToken);

        if (!string.IsNullOrWhiteSpace(smtp.Username))
        {
            // Postfix offers AUTH only after STARTTLS; fail loudly instead of sending unauthenticated.
            if (!client.Capabilities.HasFlag(SmtpCapabilities.Authentication))
            {
                throw new InvalidOperationException(
                    $"SMTP server {smtp.Host}:{smtp.Port} offers no AUTH (Security={security}, TLS={client.IsSecure}); cannot log in.");
            }
            await client.AuthenticateAsync(smtp.Username, smtp.Password ?? "", cancellationToken);
            logger.LogDebug("SMTP login as {SmtpUser} succeeded.", smtp.Username);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
    }
}
