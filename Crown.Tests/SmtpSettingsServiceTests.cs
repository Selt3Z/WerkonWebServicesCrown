using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Crown.Contracts.Settings;
using Crown.Infrastructure.HostOps;
using Crown.Infrastructure.Mail;

namespace Crown.Tests;

public sealed class SmtpSettingsServiceTests
{
    [Fact]
    public async Task Update_DoesNotReturnPassword_AndEmptyKeepsExisting()
    {
        await using var db = TestDb.Create();
        var dir = Path.Combine(Path.GetTempPath(), "crown-smtp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var svc = Create(db, dir);
            var saved = await svc.UpdateAsync(new UpdateSmtpSettingsRequest
            {
                Host = "smtp.yandex.ru",
                Port = 465,
                UseSsl = true,
                User = "box@yandex.ru",
                From = "box@yandex.ru",
                Password = "app-secret"
            }, CancellationToken.None);

            Assert.True(saved.PasswordSet);
            Assert.Equal("smtp.yandex.ru", saved.Host);

            var again = await svc.UpdateAsync(new UpdateSmtpSettingsRequest
            {
                Host = "smtp.yandex.ru",
                Port = 465,
                UseSsl = true,
                User = "box@yandex.ru",
                Password = ""
            }, CancellationToken.None);

            Assert.True(again.PasswordSet);
            var runtime = await svc.GetRuntimeAsync(CancellationToken.None);
            Assert.Equal("app-secret", runtime.Password);

            var env = await File.ReadAllTextAsync(Path.Combine(dir, ".env"));
            Assert.Contains("SMTP_PASSWORD=app-secret", env);
            Assert.DoesNotContain("PasswordSet", env);

            var stored = db.AppSettings.Single(x => x.Key == Crown.Infrastructure.Settings.AppSettingKeys.SmtpPassword);
            Assert.NotEqual("app-secret", stored.Value);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Update_RejectsBadPort()
    {
        await using var db = TestDb.Create();
        var svc = Create(db, Path.GetTempPath());
        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.UpdateAsync(new UpdateSmtpSettingsRequest { Port = 70000 }, CancellationToken.None));
    }

    private static SmtpSettingsService Create(Crown.Infrastructure.Persistence.AppDbContext db, string repo) =>
        new(
            db,
            new ConfigurationBuilder().Build(),
            Options.Create(new HostOpsOptions { RepositoryPath = repo }),
            DataProtectionProvider.Create("Crown.Tests"),
            NullLogger<SmtpSettingsService>.Instance);
}
