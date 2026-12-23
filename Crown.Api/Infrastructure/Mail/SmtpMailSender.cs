using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Crown.Infrastructure.Mail;

public sealed class SmtpMailSender : ISmtpMailSender
{
    private readonly ILogger<SmtpMailSender> _logger;

    public SmtpMailSender(ILogger<SmtpMailSender> logger)
    {
        _logger = logger;
    }

    public async Task SendAsync(
        SmtpRuntimeSettings smtp,
        string to,
        string subject,
        string body,
        CancellationToken cancellationToken)
    {
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(smtp.From));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = body };

        using var client = new SmtpClient();
        var socket = smtp.UseSsl
            ? (smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls)
            : SecureSocketOptions.StartTlsWhenAvailable;

        await client.ConnectAsync(smtp.Host, smtp.Port, socket, cancellationToken);
        if (!string.IsNullOrWhiteSpace(smtp.User))
        {
            await client.AuthenticateAsync(smtp.User, smtp.Password, cancellationToken);
        }

        await client.SendAsync(message, cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
        _logger.LogInformation("SMTP: письмо «{Subject}» отправлено на {To}.", subject, to);
    }
}
