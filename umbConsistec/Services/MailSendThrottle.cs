using System.Threading.RateLimiting;
using MailKit.Net.Smtp;
using Microsoft.Extensions.Options;

namespace umbConsistec.Services;

/// <summary>
/// App-wide limit for outgoing SMTP mails. The mail server only accepts a few mails per minute from
/// our IP address and answers with "450 4.7.1 Error: too much mail from ..." beyond that, so the
/// limit is shared by all visitors rather than applied per client.
/// </summary>
public sealed class MailSendThrottle : IDisposable
{
    private readonly RateLimiter? _limiter;

    public MailSendThrottle(IOptions<ProtectedDownloadOptions> options)
    {
        var perMinute = options.Value.MailsPerMinute;
        if (perMinute > 0)
        {
            _limiter = new SlidingWindowRateLimiter(new SlidingWindowRateLimiterOptions
            {
                PermitLimit = perMinute,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
                AutoReplenishment = true
            });
        }
    }

    /// <summary>Takes a send slot; returns <c>false</c> when the per-minute limit is used up.</summary>
    public bool TryAcquire()
    {
        if (_limiter is null) return true;
        using var lease = _limiter.AttemptAcquire();
        return lease.IsAcquired;
    }

    /// <summary>True when the SMTP server refused the mail because too many were sent ("450 4.7.1 too much mail").</summary>
    public static bool IsServerRateLimit(Exception error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is SmtpCommandException { StatusCode: SmtpStatusCode.MailboxBusy })
                return true;
            if (current.Message.Contains("4.7.1", StringComparison.Ordinal)
                || current.Message.Contains("too much mail", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public void Dispose() => _limiter?.Dispose();
}
