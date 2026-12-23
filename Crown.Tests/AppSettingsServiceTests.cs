using Crown.Domain.Entities;
using Crown.Infrastructure.Settings;

namespace Crown.Tests;

public sealed class AppSettingsServiceTests
{
    [Fact]
    public async Task IgnoreCheckMinutes_DefaultsTo120_AndAcceptsZeroAndMax()
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(120, await svc.GetRequestIgnoreCheckMinutesAsync());

        await svc.SetRequestIgnoreCheckMinutesAsync(0);
        Assert.Equal(0, await svc.GetRequestIgnoreCheckMinutesAsync());

        await svc.SetRequestIgnoreCheckMinutesAsync(10080);
        Assert.Equal(10080, await svc.GetRequestIgnoreCheckMinutesAsync());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10081)]
    public async Task IgnoreCheckMinutes_RejectsOutOfRange(int minutes)
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => svc.SetRequestIgnoreCheckMinutesAsync(minutes));
        Assert.Equal("Invalid ignore check minutes.", ex.Message);
    }

    [Fact]
    public async Task IgnoreCheckMinutes_ClampsStoredValueOnRead()
    {
        await using var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting
        {
            Key = AppSettingKeys.RequestIgnoreCheckMinutes,
            Value = "20000"
        });
        await db.SaveChangesAsync();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(10080, await svc.GetRequestIgnoreCheckMinutesAsync());
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 120)]
    [InlineData(168, 10080)]
    [InlineData(-5, 0)]
    public void ConvertLegacyIgnoreCheckHoursToMinutes_KeepsDisabledAndScales(int hours, int expected) =>
        Assert.Equal(expected, AppSettingsDefaults.ConvertLegacyIgnoreCheckHoursToMinutes(hours));

    [Fact]
    public async Task IgnoreCheckMinutes_ConvertsLegacyHoursKey()
    {
        await using var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting
        {
            Key = AppSettingKeys.RequestIgnoreCheckHours,
            Value = "2"
        });
        await db.SaveChangesAsync();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(120, await svc.GetRequestIgnoreCheckMinutesAsync());
        Assert.Equal("120", db.AppSettings.Single(x => x.Key == AppSettingKeys.RequestIgnoreCheckMinutes).Value);
        Assert.DoesNotContain(db.AppSettings, x => x.Key == AppSettingKeys.RequestIgnoreCheckHours);
    }

    [Fact]
    public async Task IgnoreCheckMinutes_LegacyZeroStaysDisabled()
    {
        await using var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting
        {
            Key = AppSettingKeys.RequestIgnoreCheckHours,
            Value = "0"
        });
        await db.SaveChangesAsync();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(0, await svc.GetRequestIgnoreCheckMinutesAsync());
    }

    [Fact]
    public async Task IgnoreCheckMinutes_PrefersMinutesKeyOverLeftoverHours()
    {
        await using var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting { Key = AppSettingKeys.RequestIgnoreCheckHours, Value = "2" });
        db.AppSettings.Add(new AppSetting { Key = AppSettingKeys.RequestIgnoreCheckMinutes, Value = "45" });
        await db.SaveChangesAsync();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(45, await svc.GetRequestIgnoreCheckMinutesAsync());
        Assert.DoesNotContain(db.AppSettings, x => x.Key == AppSettingKeys.RequestIgnoreCheckHours);
    }

    [Fact]
    public async Task BrigadeWindows_RejectInvertedRange()
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            svc.SetBrigadePlannedWindowsAsync(new TimeOnly(8, 0), new TimeOnly(7, 0), new TimeOnly(15, 0), new TimeOnly(18, 0)));
    }

    [Fact]
    public async Task IgnoreCheckIntervalMinutes_DefaultsTo5_AndAcceptsBounds()
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(5, await svc.GetRequestIgnoreCheckIntervalMinutesAsync());

        await svc.SetRequestIgnoreCheckIntervalMinutesAsync(1);
        Assert.Equal(1, await svc.GetRequestIgnoreCheckIntervalMinutesAsync());

        await svc.SetRequestIgnoreCheckIntervalMinutesAsync(60);
        Assert.Equal(60, await svc.GetRequestIgnoreCheckIntervalMinutesAsync());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task IgnoreCheckIntervalMinutes_RejectsOutOfRange(int minutes)
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => svc.SetRequestIgnoreCheckIntervalMinutesAsync(minutes));
        Assert.Equal("Invalid ignore check interval minutes.", ex.Message);
    }

    [Fact]
    public async Task IgnoreCheckIntervalMinutes_ClampsStoredValueOnRead()
    {
        await using var db = TestDb.Create();
        db.AppSettings.Add(new AppSetting
        {
            Key = AppSettingKeys.RequestIgnoreCheckIntervalMinutes,
            Value = "0"
        });
        await db.SaveChangesAsync();
        var svc = SettingsHarness.Create(db);

        Assert.Equal(1, await svc.GetRequestIgnoreCheckIntervalMinutesAsync());
    }

    [Fact]
    public async Task UpdateSettings_PersistsIgnoreMinutes()
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        var updated = await svc.UpdateSettingsAsync(new Crown.Contracts.Settings.UpdateSettingsRequest
        {
            RequestIgnoreCheckMinutes = 90,
            RequestIgnoreCheckIntervalMinutes = 10
        });

        Assert.Equal(90, updated.RequestIgnoreCheckMinutes);
        Assert.Equal(90, (await svc.GetSettingsAsync()).RequestIgnoreCheckMinutes);
        Assert.Equal(10, updated.RequestIgnoreCheckIntervalMinutes);
        Assert.Equal(10, (await svc.GetSettingsAsync()).RequestIgnoreCheckIntervalMinutes);
    }

    [Fact]
    public async Task ListPageSize_RejectsOutOfRange()
    {
        await using var db = TestDb.Create();
        var svc = SettingsHarness.Create(db);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => svc.SetListPageSizeAsync(5));
        await svc.SetListPageSizeAsync(25);
        Assert.Equal(25, await svc.GetListPageSizeAsync());
    }
}
