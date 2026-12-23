using Microsoft.AspNetCore.StaticFiles;

namespace Crown.Infrastructure.Attachments;

/// <summary>
/// Отдача вложений: MIME по расширению, inline только для безопасных типов.
/// Клиентский Content-Type не используем — иначе HTML/SVG исполняются на origin.
/// </summary>
public static class AttachmentDownload
{
    private static readonly FileExtensionContentTypeProvider Mime = new();

    private static readonly HashSet<string> InlineExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf",
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp",
        ".txt", ".csv", ".log", ".md"
    };

    public static string ResolveContentType(string? fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty);
        if (!string.IsNullOrWhiteSpace(name) && Mime.TryGetContentType(name, out var mapped))
        {
            // SVG/HTML даже с «правильным» расширением не отдаём как документ.
            if (mapped.Contains("html", StringComparison.OrdinalIgnoreCase)
                || mapped.Contains("svg", StringComparison.OrdinalIgnoreCase)
                || mapped.Contains("javascript", StringComparison.OrdinalIgnoreCase)
                || mapped.Contains("xml", StringComparison.OrdinalIgnoreCase))
            {
                return "application/octet-stream";
            }

            return mapped;
        }

        return "application/octet-stream";
    }

    public static bool CanServeInline(string? fileName)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty);
        return InlineExtensions.Contains(ext);
    }
}
