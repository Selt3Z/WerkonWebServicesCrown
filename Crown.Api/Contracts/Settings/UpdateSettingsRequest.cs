namespace Crown.Contracts.Settings;

public sealed class UpdateSettingsRequest
{
    public string? TimeZoneId { get; set; }

    public string? Theme { get; set; }

    public string? CurrencyCode { get; set; }

    public bool? HideArchivedByDefault { get; set; }

    public bool? DispatcherCanHardDelete { get; set; }

    public bool? WarehouseEnabled { get; set; }

    public int? AuditRetentionDays { get; set; }

    public int? DocumentationTrashRetentionDays { get; set; }

    public int? ListPageSize { get; set; }

    /// <summary>Макс. размер одного вложения, МБ.</summary>
    public int? MaxAttachmentFileMb { get; set; }

    /// <summary>standard | custom</summary>
    public string? BrandLogoMode { get; set; }

    public string? BrigadeMorningWindowStart { get; set; }
    public string? BrigadeMorningWindowEnd { get; set; }
    public string? BrigadeEveningWindowStart { get; set; }
    public string? BrigadeEveningWindowEnd { get; set; }

    public int? RequestIgnoreCheckMinutes { get; set; }

    public int? RequestIgnoreCheckIntervalMinutes { get; set; }
}