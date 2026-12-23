using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Settings;
using Crown.Infrastructure.Time;

namespace Crown.Tests;

internal static class SettingsHarness
{
    public static AppSettingsService Create(AppDbContext db)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppTimeZone"] = "UTC"
            })
            .Build();
        var tz = new AppTimeZone(config, NullLogger<AppTimeZone>.Instance);
        return new AppSettingsService(db, tz, config);
    }
}
