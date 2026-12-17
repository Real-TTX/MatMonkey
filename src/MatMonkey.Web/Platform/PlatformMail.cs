using System.Net.Sockets;
using System.Security.Claims;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MatPlatform;
using MimeKit;

namespace MatMonkey.Web.Platform;

public static class PlatformMail
{
    public static async Task<string?> SendTestAsync(ClaimsPrincipal user, MatSmtpSettings smtp,
        string recipient, CancellationToken ct)
    {
        if (!Accounts.IsAdmin(user))
            throw new UnauthorizedAccessException();
        if (!smtp.IsConfigured)
            return "Verbinde MatSMTP zuerst mit diesem Server.";
        if (!MailboxAddress.TryParse(smtp.FromAddress ?? "", out var sender))
            return "Hinterlege eine gültige Absenderadresse in MATSMTP_FROM.";
        if (recipient.Length is 0 or > 254 || !MailboxAddress.TryParse(recipient, out var mailbox)
            || mailbox.Address != recipient.Trim() || recipient.Any(char.IsControl))
            return "Gib eine gültige E-Mail-Adresse als Empfänger ein.";

        var message = new MimeMessage();
        message.From.Add(sender);
        message.To.Add(mailbox);
        message.Subject = "MatMonkey · Testnachricht";
        message.Body = new TextPart("plain") { Text = "MatMonkey hat diese Testnachricht über MatSMTP versendet." };
        var encryption = smtp.Tls switch
        {
            MatSmtpTls.Tls => SecureSocketOptions.SslOnConnect,
            MatSmtpTls.StartTls => SecureSocketOptions.StartTls,
            _ => SecureSocketOptions.None
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var client = new SmtpClient();
            await client.ConnectAsync(smtp.Host!, smtp.Port, encryption, deadline.Token);
            if (smtp.HasCredentials)
                await client.AuthenticateAsync(smtp.Username!, smtp.Password ?? "", deadline.Token);
            await client.SendAsync(message, deadline.Token);
            await client.DisconnectAsync(true, deadline.Token);
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return "MatSMTP hat nicht rechtzeitig geantwortet.";
        }
        catch (Exception ex) when (ex is IOException or SocketException or MailKit.Security.AuthenticationException
            or ProtocolException or CommandException or NotSupportedException or InvalidOperationException or ArgumentException)
        {
            // Provider replies may contain addresses or credentials.
            return "Der Versand ist fehlgeschlagen. Prüfe die Adresse, das Zertifikat und die Zugangsdaten von MatSMTP.";
        }
    }
}
