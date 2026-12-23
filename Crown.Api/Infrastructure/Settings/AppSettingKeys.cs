namespace Crown.Infrastructure.Settings;

public static class AppSettingKeys
{
    public const string TimeZone = "AppTimeZone";

    public const string Theme = "AppTheme";

    public const string OrganizationProfile = "OrganizationProfile";

    public const string OrganizationLogo = "OrganizationLogo";

    /// <summary>standard | custom — какой логотип в шапке/логине.</summary>
    public const string BrandLogoMode = "BrandLogoMode";

    public const string CurrencyCode = "CurrencyCode";

    public const string HideArchivedByDefault = "HideArchivedByDefault";

    public const string DispatcherCanHardDelete = "DispatcherCanHardDelete";

    public const string WarehouseEnabled = "WarehouseEnabled";

    public const string AuditRetentionDays = "AuditRetentionDays";

    /// <summary>Сколько дней файлы/папки документации лежат в корзине.</summary>
    public const string DocumentationTrashRetentionDays = "DocumentationTrashRetentionDays";

    public const string ListPageSize = "ListPageSize";

    /// <summary>Макс. размер одного вложения UI (мегабайты).</summary>
    public const string MaxAttachmentFileMb = "MaxAttachmentFileMb";

    /// <summary>Утреннее окно подачи плановых заявок бригадой (TimeOnly HH:mm).</summary>
    public const string BrigadeMorningWindowStart = "BrigadeMorningWindowStart";
    public const string BrigadeMorningWindowEnd = "BrigadeMorningWindowEnd";

    /// <summary>Вечернее окно подачи плановых заявок бригадой (TimeOnly HH:mm).</summary>
    public const string BrigadeEveningWindowStart = "BrigadeEveningWindowStart";
    public const string BrigadeEveningWindowEnd = "BrigadeEveningWindowEnd";

    /// <summary>Через сколько минут после подачи/ознакомления проверять заявку без внимания.</summary>
    public const string RequestIgnoreCheckMinutes = "RequestIgnoreCheckMinutes";

    /// <summary>Как часто фоновая проверка заявок без внимания запускается, минут.</summary>
    public const string RequestIgnoreCheckIntervalMinutes = "RequestIgnoreCheckIntervalMinutes";

    /// <summary>Устаревший ключ: значение хранилось в часах. Читаем только для конвертации в минуты.</summary>
    public const string RequestIgnoreCheckHours = "RequestIgnoreCheckHours";

    public const string SmtpHost = "SmtpHost";
    public const string SmtpPort = "SmtpPort";
    public const string SmtpUseSsl = "SmtpUseSsl";
    public const string SmtpUser = "SmtpUser";
    public const string SmtpFrom = "SmtpFrom";
    /// <summary>Пароль SMTP: в БД ciphertext DataProtection, в ответе API не отдаём. Пишется ещё в .env.</summary>
    public const string SmtpPassword = "SmtpPassword";

    /// <summary>true — администратор задал пароль учётки test для очного теста ПБиОТ.</summary>
    public const string PbiotPasswordSet = "PbiotPasswordSet";

    public const string PbiotDurationMinutes = "PbiotDurationMinutes";

    public const string PbiotMaxErrors = "PbiotMaxErrors";
}