using System.Net;
using System.Net.Http.Json;

namespace Crown.Tests.Integration;

public sealed class BackupLampTests
{
    [Fact]
    public async Task AdminAlerts_BackupMissingOrFailed_AdminOnly_ClearsAfterSuccessToday()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        using var user = factory.CreateClient();
        await LoginAsync(user, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);

        // Файла статуса нет — баннер «за сегодня нет», лампочка должна гореть.
        var missing = await admin.GetFromJsonAsync<Alerts>("/api/system/admin-alerts");
        Assert.NotNull(missing);
        Assert.True(missing.HasBackupAlert);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/system/admin-alerts")).StatusCode);

        Directory.CreateDirectory(Path.GetDirectoryName(factory.BackupStatusPath)!);
        await File.WriteAllTextAsync(factory.BackupStatusPath, """
            {"lastRunUtc":"2020-01-01T00:00:00Z","lastStatus":"error","lastMessage":"disk full","isRunning":false}
            """);
        var failed = await admin.GetFromJsonAsync<Alerts>("/api/system/admin-alerts");
        Assert.NotNull(failed);
        Assert.True(failed.HasBackupAlert);
        Assert.True(failed.HasBackupFailedAlert);

        var nowUtc = DateTime.UtcNow.ToString("O");
        await File.WriteAllTextAsync(factory.BackupStatusPath, $$"""
            {"lastRunUtc":"{{nowUtc}}","lastStatus":"success","lastMessage":"ok","isRunning":false,"progressPercent":100}
            """);
        var ok = await admin.GetFromJsonAsync<Alerts>("/api/system/admin-alerts");
        Assert.NotNull(ok);
        Assert.False(ok.HasBackupAlert);
        Assert.False(ok.HasBackupFailedAlert);
        Assert.False(ok.HasDatabaseAlert);
        Assert.False(ok.HasSchemaAlert);
        // Диски ≥90% тоже входят в HasAnyAlert — на агентской машине они могут быть красными.
        Assert.Equal(ok.HasBackupAlert || ok.HasDiskAlert || ok.HasDatabaseAlert || ok.HasSchemaAlert, ok.HasAnyAlert);
    }

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new { userName, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private sealed class Alerts
    {
        public bool HasBackupAlert { get; set; }
        public bool HasBackupFailedAlert { get; set; }
        public bool HasSchemaAlert { get; set; }
        public bool HasDiskAlert { get; set; }
        public bool HasDatabaseAlert { get; set; }
        public bool HasAnyAlert { get; set; }
    }
}
