using Crown.Web.Models;

namespace Crown.Web.Services;

/// <summary>Текущий лимит вложений из настроек — для подписи у поля и проверки до отправки.</summary>
public static class AttachmentLimitUi
{
    public static async Task<int> LoadMbAsync(CrownApiClient api, CancellationToken ct)
    {
        var settings = await api.GetAsync<SettingsResponse>("api/settings", ct);
        if (settings.Ok && settings.Data is { MaxAttachmentFileMb: > 0 })
        {
            return settings.Data.MaxAttachmentFileMb;
        }

        return 100;
    }

    public static long ToBytes(int maxMb) => maxMb * 1024L * 1024L;

    public static string TooLargeMessage(int maxMb, string? fileName = null) =>
        string.IsNullOrWhiteSpace(fileName)
            ? $"Файл слишком большой (макс. {maxMb} МБ)."
            : $"Файл «{fileName}» слишком большой (макс. {maxMb} МБ).";
}
