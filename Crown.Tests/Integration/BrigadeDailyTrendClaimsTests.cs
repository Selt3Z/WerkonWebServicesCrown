using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crown.Contracts.Auth;
using Crown.Contracts.BrigadeRating;
using Crown.Domain.Entities;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

/// <summary>Динамика дашборда: ClaimCount по дню/месяцу из остановок + проверок + сводки СВ.</summary>
public sealed class BrigadeDailyTrendClaimsTests : IClassFixture<CrownApiFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CrownApiFactory _factory;

    public BrigadeDailyTrendClaimsTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Dashboard_TrendClaimCount_BucketsInspectionsSvAndStoppages()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "921");

        await CreateInspectionAsync(client, brigadeId, new DateOnly(2026, 3, 10), remarks:
        [
            new SaveInspectionRemarkRequest { Text = "ПДК-1", IsManual = true },
            new SaveInspectionRemarkRequest { Text = "ПДК-2", IsManual = true }
        ]);
        await CreateVisitAsync(client, brigadeId, new DateOnly(2026, 3, 11),
        [
            new SaveSupervisorViolationRequest { ViolationTypeText = "СВ-1", IsManual = true }
        ]);
        await CreateStoppageAsync(client, brigadeId, new DateOnly(2026, 3, 12));

        var daily = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?from=2026-03-10&to=2026-03-12",
            Json);
        Assert.NotNull(daily);
        Assert.Equal(3, daily.DailyTrend.Count);

        var d10 = Assert.Single(daily.DailyTrend, x => x.Date == new DateOnly(2026, 3, 10));
        Assert.Equal(2, d10.ClaimCount);
        Assert.Equal(0, d10.StoppageCount);
        Assert.Equal(0, d10.RemarkCount);
        Assert.Equal(0m, d10.Hours);

        var d11 = Assert.Single(daily.DailyTrend, x => x.Date == new DateOnly(2026, 3, 11));
        Assert.Equal(1, d11.ClaimCount);
        Assert.Equal(0, d11.StoppageCount);

        var d12 = Assert.Single(daily.DailyTrend, x => x.Date == new DateOnly(2026, 3, 12));
        Assert.Equal(1, d12.ClaimCount);
        Assert.Equal(1, d12.StoppageCount);
        Assert.Equal(1, d12.RemarkCount);
        Assert.True(d12.Hours > 0);

        var year = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?period=year&year=2026",
            Json);
        Assert.NotNull(year);
        var march = Assert.Single(year.DailyTrend, x => x.Date == new DateOnly(2026, 3, 1));
        Assert.Equal(4, march.ClaimCount);
        Assert.Equal(1, march.StoppageCount);
        Assert.Equal(1, march.RemarkCount);
    }

    private HttpClient CreateCookieClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static async Task LoginAdminAsync(HttpClient client)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            userName = CrownApiFactory.AdminUserName,
            password = CrownApiFactory.AdminPassword
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private static async Task<Guid> CreateBrigadeAsync(HttpClient client, string number)
    {
        var response = await client.PostAsJsonAsync("/api/users", new SaveUserRequest
        {
            UserName = $"brigade{number}",
            Password = "Brigade123",
            DisplayName = $"Бригада {number}",
            Role = "Brigade",
            BrigadeNumber = number,
            BrigadeWorkshop = "ЦДНГ-1",
            IsActive = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<UserListItemResponse>(Json);
        Assert.NotNull(user);
        return user.Id;
    }

    private static async Task CreateInspectionAsync(
        HttpClient client,
        Guid brigadeId,
        DateOnly date,
        List<SaveInspectionRemarkRequest> remarks)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/inspections",
            new SaveBrigadeInspectionRequest
            {
                Kind = BrigadeInspectionKind.Pdk,
                ReportDate = date,
                BrigadeUserId = brigadeId,
                CheckerName = "Проверяющий Тест",
                Remarks = remarks
            },
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"Ожидали 201, получили {(int)response.StatusCode}: {body}");
    }

    private static async Task CreateVisitAsync(
        HttpClient client,
        Guid brigadeId,
        DateOnly date,
        List<SaveSupervisorViolationRequest> violations)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/supervisor-summary",
            new SaveSupervisorVisitRequest
            {
                BrigadeUserId = brigadeId,
                WellNumber = "12",
                VisitDate = date,
                SupervisorName = "Супервайзер Тест",
                Violations = violations
            },
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created,
            $"Ожидали 200/201, получили {(int)response.StatusCode}: {body}");
    }

    private static async Task CreateStoppageAsync(HttpClient client, Guid brigadeId, DateOnly date)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/stoppages",
            new SaveBrigadeStoppageRequest
            {
                BrigadeUserId = brigadeId,
                ReportDate = date,
                StoppedByName = "Мастер Тест",
                StoppedAt = new TimeOnly(8, 0),
                RestartedAt = new TimeOnly(10, 0),
                WorkDescription = "Работа тест",
                IsWorkManual = true,
                Remarks =
                [
                    new SaveStoppageRemarkRequest { Text = "Ост-1", IsManual = true }
                ]
            },
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"Ожидали 201, получили {(int)response.StatusCode}: {body}");
    }
}
