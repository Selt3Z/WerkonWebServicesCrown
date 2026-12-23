using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Crown.Infrastructure.Import;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Time;

namespace Crown.Tests;

public sealed class AppTimeZoneAndPagingTests
{
    [Fact]
    public void Utc_DayRange_IsCalendarDay()
    {
        var tz = CreateUtc();
        var (start, end) = tz.GetDayRangeUtc(new DateOnly(2026, 12, 21));

        Assert.Equal(new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc), end);
        Assert.Equal("UTC", tz.TimeZoneId);
    }

    [Fact]
    public void MonthRange_IsHalfOpen()
    {
        var tz = CreateUtc();
        var (start, end) = tz.GetMonthRangeUtc(2026, 12);

        Assert.Equal(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), start);
        Assert.Equal(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), end);
    }

    [Fact]
    public async Task ToPagedResponse_HasMore_WhenExtraRow()
    {
        await using var db = TestDb.Create();
        for (var i = 1; i <= 3; i++)
        {
            db.ServiceRequests.Add(TestDb.Request(id: i));
        }

        await db.SaveChangesAsync();

        var page = await db.ServiceRequests
            .OrderBy(x => x.Id)
            .ToPagedResponseAsync(skip: 0, take: 2, CancellationToken.None);

        Assert.Equal(2, page.Items.Count);
        Assert.True(page.HasMore);
        Assert.Equal(1, page.Items[0].Id);
    }

    [Fact]
    public async Task FindOrCreateAct_ReusesNormKey()
    {
        await using var db = TestDb.Create();
        var first = await CatalogTextLookup.FindOrCreateActAsync(db, "  Ёлка   пункт ", CancellationToken.None);
        var second = await CatalogTextLookup.FindOrCreateActAsync(db, "елка пункт", CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(1, await db.StoppageActItems.CountAsync());
    }

    private static AppTimeZone CreateUtc()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AppTimeZone"] = "UTC" })
            .Build();
        return new AppTimeZone(config, NullLogger<AppTimeZone>.Instance);
    }
}
