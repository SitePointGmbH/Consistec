using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;

namespace umbConsistec.Services;

/// <summary>
/// Builds a log-friendly description of an SMTP failure: exception chain, SMTP status/error codes and
/// the server's answer. Email addresses are masked so no visitor data ends up in the log.
/// </summary>
public static partial class SmtpErrorDescription
{
    public static string Describe(Exception error)
    {
        var builder = new StringBuilder();
        var depth = 0;
        for (var current = error; current is not null && depth < 6; current = current.InnerException, depth++)
        {
            if (depth > 0) builder.Append(" --> ");
            builder.Append(current.GetType().Name);

            switch (current)
            {
                case SmtpCommandException command:
                    // ErrorCode: which step failed (SenderNotAccepted, RecipientNotAccepted, MessageNotAccepted, UnexpectedStatusCode).
                    builder.Append($" [Step={command.ErrorCode}, Status={(int)command.StatusCode} {command.StatusCode}]");
                    break;
                case SmtpProtocolException:
                    builder.Append(" [protocol error]");
                    break;
                case AuthenticationException:
                    builder.Append(" [login rejected: check username/password]");
                    break;
                case SslHandshakeException:
                    builder.Append(" [TLS handshake failed: check port/SecureSocketOptions/certificate]");
                    break;
                case ServiceNotConnectedException:
                    builder.Append(" [not connected]");
                    break;
                case SocketException socket:
                    builder.Append($" [Socket={socket.SocketErrorCode}]");
                    break;
            }

            builder.Append(": ").Append(Mask(current.Message));
        }
        return builder.ToString();
    }

    private static string Mask(string message) => EmailAddress().Replace(message, "<address>");

    [GeneratedRegex(@"[^\s<>""'()]+@[^\s<>""'()]+")]
    private static partial Regex EmailAddress();
}
