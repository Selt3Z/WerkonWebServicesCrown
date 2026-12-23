using System.Net.Mail;

namespace Crown.Infrastructure.Identity;

/// <summary>Почта учётки: пусто и *@local считаем незаполненными.</summary>
public static class UserEmail
{
    public const int MaxLength = 256;

    public static string? Normalize(string? email)
    {
        var trimmed = (email ?? string.Empty).Trim();
        if (trimmed.Length == 0 || IsFakeLocal(trimmed))
        {
            return null;
        }

        return trimmed;
    }

    public static bool IsFakeLocal(string? email) =>
        !string.IsNullOrWhiteSpace(email)
        && email.Trim().EndsWith("@local", StringComparison.OrdinalIgnoreCase);

    public static bool IsValid(string email)
    {
        if (email.Length > MaxLength || email.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var parsed = new MailAddress(email);
            return string.Equals(parsed.Address, email, StringComparison.OrdinalIgnoreCase)
                && parsed.Host.Contains('.', StringComparison.Ordinal);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public static string? ForResponse(string? email)
    {
        var normalized = Normalize(email);
        return normalized;
    }
}
