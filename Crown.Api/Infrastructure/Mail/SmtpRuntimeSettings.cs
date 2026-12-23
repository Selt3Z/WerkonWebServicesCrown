namespace Crown.Infrastructure.Mail;

public sealed class SmtpRuntimeSettings
{
    public string Host { get; init; } = string.Empty;
    public int Port { get; init; } = 465;
    public bool UseSsl { get; init; } = true;
    public string User { get; init; } = string.Empty;
    public string From { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host)
        && Port is > 0 and <= 65535
        && !string.IsNullOrWhiteSpace(From)
        && !string.IsNullOrWhiteSpace(Password);
}
