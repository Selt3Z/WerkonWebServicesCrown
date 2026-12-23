using Crown.Infrastructure.Mail;

namespace Crown.Tests;

public sealed class EnvFileStoreTests
{
    [Fact]
    public void Upsert_CreatesUpdatesAndQuotesSpecialChars()
    {
        var dir = Path.Combine(Path.GetTempPath(), "crown-env-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, ".env");
        try
        {
            File.WriteAllLines(path, ["KEEP=1", "SMTP_HOST=old"]);

            EnvFileStore.Upsert(path, new Dictionary<string, string?>
            {
                ["SMTP_HOST"] = "smtp.yandex.ru",
                ["SMTP_PASSWORD"] = "p@ss word"
            });

            var lines = File.ReadAllLines(path);
            Assert.Contains("KEEP=1", lines);
            Assert.Contains("SMTP_HOST=smtp.yandex.ru", lines);
            Assert.Contains("SMTP_PASSWORD=\"p@ss word\"", lines);

            EnvFileStore.Upsert(path, new Dictionary<string, string?>
            {
                ["SMTP_HOST"] = null
            });
            Assert.DoesNotContain(File.ReadAllLines(path), l => l.StartsWith("SMTP_HOST=", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Upsert_RejectsNewlines()
    {
        var path = Path.Combine(Path.GetTempPath(), "crown-env-" + Guid.NewGuid().ToString("N"), ".env");
        Assert.Throws<ArgumentException>(() =>
            EnvFileStore.Upsert(path, new Dictionary<string, string?>
            {
                ["SMTP_PASSWORD"] = "x\nINJECTED=1"
            }));
    }
}
