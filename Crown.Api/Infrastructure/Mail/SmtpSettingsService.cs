using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Crown.Contracts.Settings;
using Crown.Domain.Entities;
using Crown.Infrastructure.HostOps;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Settings;

namespace Crown.Infrastructure.Mail;

public sealed class SmtpSettingsService
{
    private const string PasswordProtectorPurpose = "Crown.Smtp.Password.v1";

    private readonly AppDbContext _db;
    private readonly IConfiguration _configuration;
    private readonly HostOpsOptions _hostOps;
    private readonly IDataProtector _passwordProtector;
    private readonly ILogger<SmtpSettingsService> _logger;

    public SmtpSettingsService(
        AppDbContext db,
        IConfiguration configuration,
        IOptions<HostOpsOptions> hostOps,
        IDataProtectionProvider dataProtection,
        ILogger<SmtpSettingsService> logger)
    {
        _db = db;
        _configuration = configuration;
        _hostOps = hostOps.Value;
        _passwordProtector = dataProtection.CreateProtector(PasswordProtectorPurpose);
        _logger = logger;
    }

    public async Task<SmtpSettingsResponse> GetPublicAsync(CancellationToken cancellationToken)
    {
        var runtime = await GetRuntimeAsync(cancellationToken);
        return new SmtpSettingsResponse
        {
            Host = runtime.Host,
            Port = runtime.Port,
            UseSsl = runtime.UseSsl,
            User = runtime.User,
            From = runtime.From,
            PasswordSet = !string.IsNullOrWhiteSpace(runtime.Password)
        };
    }

    public async Task<SmtpRuntimeSettings> GetRuntimeAsync(CancellationToken cancellationToken)
    {
        var host = await ReadAsync(AppSettingKeys.SmtpHost, cancellationToken)
            ?? _configuration["Smtp:Host"]
            ?? _configuration["SMTP_HOST"]
            ?? string.Empty;
        var portRaw = await ReadAsync(AppSettingKeys.SmtpPort, cancellationToken)
            ?? _configuration["Smtp:Port"]
            ?? _configuration["SMTP_PORT"];
        var sslRaw = await ReadAsync(AppSettingKeys.SmtpUseSsl, cancellationToken)
            ?? _configuration["Smtp:UseSsl"]
            ?? _configuration["SMTP_USE_SSL"];
        var user = await ReadAsync(AppSettingKeys.SmtpUser, cancellationToken)
            ?? _configuration["Smtp:User"]
            ?? _configuration["SMTP_USER"]
            ?? string.Empty;
        var from = await ReadAsync(AppSettingKeys.SmtpFrom, cancellationToken)
            ?? _configuration["Smtp:From"]
            ?? _configuration["SMTP_FROM"]
            ?? string.Empty;
        // Пароль: БД (после сохранения из UI) → env контейнера.
        var storedPassword = await ReadAsync(AppSettingKeys.SmtpPassword, cancellationToken);
        var password = UnprotectPassword(storedPassword)
            ?? _configuration["Smtp:Password"]
            ?? _configuration["SMTP_PASSWORD"]
            ?? string.Empty;

        var port = int.TryParse(portRaw, out var parsedPort) ? parsedPort : AppSettingsDefaults.SmtpPort;
        if (port is < 1 or > 65535)
        {
            port = AppSettingsDefaults.SmtpPort;
        }

        var useSsl = string.IsNullOrWhiteSpace(sslRaw)
            ? AppSettingsDefaults.SmtpUseSsl
            : bool.TryParse(sslRaw, out var parsedSsl) ? parsedSsl : AppSettingsDefaults.SmtpUseSsl;

        if (string.IsNullOrWhiteSpace(from) && !string.IsNullOrWhiteSpace(user))
        {
            from = user;
        }

        return new SmtpRuntimeSettings
        {
            Host = host.Trim(),
            Port = port,
            UseSsl = useSsl,
            User = user.Trim(),
            From = from.Trim(),
            Password = password
        };
    }

    public async Task<SmtpSettingsResponse> UpdateAsync(
        UpdateSmtpSettingsRequest request,
        CancellationToken cancellationToken)
    {
        var host = (request.Host ?? string.Empty).Trim();
        var user = (request.User ?? string.Empty).Trim();
        var from = (request.From ?? string.Empty).Trim();
        var port = request.Port ?? AppSettingsDefaults.SmtpPort;
        var useSsl = request.UseSsl ?? AppSettingsDefaults.SmtpUseSsl;

        if (port is < 1 or > 65535)
        {
            throw new ArgumentException("Порт SMTP должен быть от 1 до 65535.");
        }

        if (from.Length == 0 && user.Length > 0)
        {
            from = user;
        }

        await WriteAsync(AppSettingKeys.SmtpHost, host, cancellationToken);
        await WriteAsync(AppSettingKeys.SmtpPort, port.ToString(), cancellationToken);
        await WriteAsync(AppSettingKeys.SmtpUseSsl, useSsl.ToString(), cancellationToken);
        await WriteAsync(AppSettingKeys.SmtpUser, user, cancellationToken);
        await WriteAsync(AppSettingKeys.SmtpFrom, from, cancellationToken);

        var password = request.Password;
        var passwordChanged = !string.IsNullOrEmpty(password);
        if (passwordChanged)
        {
            EnsureNoNewlines(password!, "пароль SMTP");
            await WriteAsync(AppSettingKeys.SmtpPassword, _passwordProtector.Protect(password!), cancellationToken);
        }

        EnsureNoNewlines(host, "хост SMTP");
        EnsureNoNewlines(user, "пользователь SMTP");
        EnsureNoNewlines(from, "отправитель SMTP");

        var storedPassword = UnprotectPassword(await ReadAsync(AppSettingKeys.SmtpPassword, cancellationToken))
            ?? string.Empty;
        TryWriteEnv(host, port, useSsl, user, from, passwordChanged ? password! : storedPassword);

        return await GetPublicAsync(cancellationToken);
    }

    private void TryWriteEnv(
        string host,
        int port,
        bool useSsl,
        string user,
        string from,
        string password)
    {
        var repo = _hostOps.RepositoryPath;
        if (string.IsNullOrWhiteSpace(repo) || !Directory.Exists(repo))
        {
            _logger.LogWarning("SMTP: каталог репозитория недоступен, .env не обновлён ({Repo}).", repo);
            return;
        }

        try
        {
            EnvFileStore.Upsert(
                Path.Combine(repo, ".env"),
                new Dictionary<string, string?>
                {
                    ["SMTP_HOST"] = host,
                    ["SMTP_PORT"] = port.ToString(),
                    ["SMTP_USE_SSL"] = useSsl ? "true" : "false",
                    ["SMTP_USER"] = user,
                    ["SMTP_FROM"] = from,
                    ["SMTP_PASSWORD"] = password
                });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SMTP: не удалось записать .env.");
        }
    }

    /// <summary>Старые записи могли лежать открытым текстом — читаем и их.</summary>
    private string? UnprotectPassword(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return stored;
        }

        try
        {
            return _passwordProtector.Unprotect(stored);
        }
        catch (Exception)
        {
            return stored;
        }
    }

    private static void EnsureNoNewlines(string value, string field)
    {
        if (value.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException($"Поле «{field}» не должно содержать перевод строки.");
        }
    }

    private async Task<string?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        return await _db.AppSettings
            .AsNoTracking()
            .Where(x => x.Key == key)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task WriteAsync(string key, string value, CancellationToken cancellationToken)
    {
        var setting = await _db.AppSettings.FirstOrDefaultAsync(x => x.Key == key, cancellationToken);
        if (setting is null)
        {
            _db.AppSettings.Add(new AppSetting { Key = key, Value = value });
        }
        else
        {
            setting.Value = value;
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
