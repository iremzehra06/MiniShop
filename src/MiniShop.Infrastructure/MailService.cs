using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MiniShop.Application;

namespace MiniShop.Infrastructure;

public sealed record MailSettings(string Host, int Port, string From, bool StartTls, string? User, string? Password);

public sealed class MailService(MailSettings settings) : IEmailService
{
    public async Task Send(string email, string subject, string html)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(settings.From));
        message.To.Add(MailboxAddress.Parse(email));
        message.Subject = subject;
        message.Body = new TextPart("html") { Text = html };
        using var client = new SmtpClient();
        await client.ConnectAsync(settings.Host, settings.Port,
            settings.StartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.None);
        if (!string.IsNullOrEmpty(settings.User))
            await client.AuthenticateAsync(settings.User, settings.Password ?? "");
        await client.SendAsync(message);
        await client.DisconnectAsync(true);
    }
}
