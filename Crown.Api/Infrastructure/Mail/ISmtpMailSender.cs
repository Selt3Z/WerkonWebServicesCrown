namespace Crown.Infrastructure.Mail;

public interface ISmtpMailSender
{
    Task SendAsync(
        SmtpRuntimeSettings smtp,
        string to,
        string subject,
        string body,
        CancellationToken cancellationToken);
}
