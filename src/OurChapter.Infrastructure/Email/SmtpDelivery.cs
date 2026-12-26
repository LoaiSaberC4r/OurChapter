using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using MimeKit;
namespace OurChapter.Infrastructure.Email;

public sealed record EmailMessage(string To, string Subject, string Body);
public interface IEmailSender { Task SendAsync(EmailMessage message, CancellationToken ct); }

internal sealed class SmtpDelivery(IConfiguration config, IHostEnvironment environment) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mail = new MimeMessage();
        mail.From.Add(MailboxAddress.Parse(config["Smtp:From"] ?? throw new InvalidOperationException("Smtp:From")));
        mail.To.Add(MailboxAddress.Parse(message.To));
        mail.Subject = message.Subject;
        mail.Body = new TextPart("plain") { Text = message.Body };
        var host = config["Smtp:Host"] ?? throw new InvalidOperationException("Smtp:Host");
        var port = config.GetValue("Smtp:Port", 587);
        var security = ResolveSecurity(config["Smtp:Security"], host, environment);
        using var client = new SmtpClient { Timeout = 30000 };
        await client.ConnectAsync(host, port, security, ct);
        if (config["Smtp:User"] is { Length: > 0 } user)
            await client.AuthenticateAsync(user, config["Smtp:Password"] ?? throw new InvalidOperationException("Smtp:Password"), ct);
        await client.SendAsync(mail, ct);
        await client.DisconnectAsync(true, ct);
    }

    internal static SecureSocketOptions ResolveSecurity(string? configured, string host, IHostEnvironment environment)
    {
        if (string.IsNullOrWhiteSpace(configured) || string.Equals(configured, "StartTls", StringComparison.OrdinalIgnoreCase))
            return SecureSocketOptions.StartTls;
        if (string.Equals(configured, "SslOnConnect", StringComparison.OrdinalIgnoreCase))
            return SecureSocketOptions.SslOnConnect;
        if (string.Equals(configured, "None", StringComparison.OrdinalIgnoreCase))
        {
            var loopback = string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(host, "::1", StringComparison.OrdinalIgnoreCase);
            if (!environment.IsProduction() && loopback) return SecureSocketOptions.None;
            throw new InvalidOperationException("SMTP TLS is required outside loopback development.");
        }
        throw new InvalidOperationException("Unsupported Smtp:Security mode. Use StartTls or SslOnConnect.");
    }
}

public static class Envelope
{
    public static IDataProtector For(IDataProtectionProvider keys, string id, string email)
        => keys.CreateProtector("OurChapter.Email.v1", id, email);
}
