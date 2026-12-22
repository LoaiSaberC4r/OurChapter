using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using MimeKit;
namespace OurChapter.Infrastructure.Email;

public sealed record EmailMessage(string To, string Subject, string Body);
public interface IEmailSender { Task SendAsync(EmailMessage message, CancellationToken ct); }

internal sealed class SmtpDelivery(IConfiguration config) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mail = new MimeMessage();
        mail.From.Add(MailboxAddress.Parse(config["Smtp:From"] ?? throw new InvalidOperationException("Smtp:From")));
        mail.To.Add(MailboxAddress.Parse(message.To));
        mail.Subject = message.Subject;
        mail.Body = new TextPart("plain") { Text = message.Body };
        using var client = new SmtpClient { Timeout = 30000 };
        await client.ConnectAsync(config["Smtp:Host"] ?? throw new InvalidOperationException("Smtp:Host"),
            config.GetValue("Smtp:Port", 587), SecureSocketOptions.StartTls, ct);
        if (config["Smtp:User"] is { Length: > 0 } user)
            await client.AuthenticateAsync(user, config["Smtp:Password"] ?? throw new InvalidOperationException("Smtp:Password"), ct);
        await client.SendAsync(mail, ct);
        await client.DisconnectAsync(true, ct);
    }
}

public static class Envelope
{
    public static IDataProtector For(IDataProtectionProvider keys, string id, string email)
        => keys.CreateProtector("OurChapter.Email.v1", id, email);
}
