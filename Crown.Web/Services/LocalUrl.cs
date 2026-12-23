namespace Crown.Web.Services;

public static class LocalUrl
{
    /// <summary>Только относительный путь приложения, без схемы и protocol-relative //.</summary>
    public static bool IsLocal(string? url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.StartsWith('/')
        && !url.StartsWith("//", StringComparison.Ordinal)
        && !url.Contains('\\')
        && !url.Contains("://", StringComparison.Ordinal);
}
