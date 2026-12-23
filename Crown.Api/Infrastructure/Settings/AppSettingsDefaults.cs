namespace Crown.Infrastructure.Settings;

public static class AppSettingsDefaults
{
    public const string CurrencyCode = "RUB";

    public const int CurrencyDecimalPlaces = 2;

    public const bool HideArchivedByDefault = true;

    public const bool DispatcherCanHardDelete = false;

    public const bool WarehouseEnabled = true;

    public const int AuditRetentionDays = 30;

    public const int DocumentationTrashRetentionDays = 7;

    public const int ListPageSize = 30;

    /// <summary>Макс. размер вложения по умолчанию, МБ.</summary>
    public const int MaxAttachmentFileMb = 100;

    /// <summary>Утро: [04:00, 07:00).</summary>
    public static readonly TimeOnly BrigadeMorningWindowStart = new(4, 0);
    public static readonly TimeOnly BrigadeMorningWindowEnd = new(7, 0);

    /// <summary>Вечер: [15:00, 18:00).</summary>
    public static readonly TimeOnly BrigadeEveningWindowStart = new(15, 0);
    public static readonly TimeOnly BrigadeEveningWindowEnd = new(18, 0);

    /// <summary>Проверка заявок без внимания, минут. 0 — выключено. 120 = прежние 2 часа.</summary>
    public const int RequestIgnoreCheckMinutes = 120;

    public const int MinRequestIgnoreCheckMinutes = 0;

    /// <summary>7 суток: тот же потолок, что раньше давали 168 часов.</summary>
    public const int MaxRequestIgnoreCheckMinutes = 10080;

    public const int PbiotDurationMinutes = 20;

    public const int MinPbiotDurationMinutes = 1;

    public const int MaxPbiotDurationMinutes = 180;

    public const int PbiotMaxErrors = 5;

    public const int MinPbiotMaxErrors = 0;

    public const int MaxPbiotMaxErrors = 100;

    /// <summary>Пауза между запусками фоновой проверки, минут.</summary>
    public const int RequestIgnoreCheckIntervalMinutes = 5;

    public const int MinRequestIgnoreCheckIntervalMinutes = 1;

    /// <summary>Реже раза в час нет смысла: письмо и так уходит с задержкой порога.</summary>
    public const int MaxRequestIgnoreCheckIntervalMinutes = 60;

    /// <summary>
    /// Старое значение в часах → минуты. 0 остаётся выключенным, иначе часы * 60 с потолком 7 суток.
    /// </summary>
    public static int ConvertLegacyIgnoreCheckHoursToMinutes(int hours)
    {
        if (hours <= 0)
        {
            return 0;
        }

        // Защита от переполнения: даже 168 часов уже упираются в Max.
        if (hours > MaxRequestIgnoreCheckMinutes / 60)
        {
            return MaxRequestIgnoreCheckMinutes;
        }

        return hours * 60;
    }

    public const int SmtpPort = 465;
    public const bool SmtpUseSsl = true;
}