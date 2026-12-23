namespace Crown.Contracts.Settings;

public sealed class SmtpSettingsResponse
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 465;
    public bool UseSsl { get; set; } = true;
    public string User { get; set; } = string.Empty;
    public string From { get; set; } = string.Empty;
    /// <summary>Пароль уже задан. Само значение не отдаём.</summary>
    public bool PasswordSet { get; set; }
}

public sealed class UpdateSmtpSettingsRequest
{
    public string? Host { get; set; }
    public int? Port { get; set; }
    public bool? UseSsl { get; set; }
    public string? User { get; set; }
    public string? From { get; set; }
    /// <summary>Пусто — пароль не меняем.</summary>
    public string? Password { get; set; }
}
