namespace Crown.Infrastructure.Identity;

/// <summary>Логин храним в нижнем регистре: Admin и admin — одна учётка.</summary>
public static class LoginNormalizer
{
    public static string Normalize(string? userName) =>
        (userName ?? string.Empty).Trim().ToLowerInvariant();
}
