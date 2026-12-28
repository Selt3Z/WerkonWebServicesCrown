using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crown.Contracts.Auth;
using Crown.Contracts.BrigadeRating;
using Crown.Domain.Entities;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

/// <summary>Списки рейтинга: фильтр по цеху и бригаде.</summary>
public sealed class BrigadeRatingListWorkshopFilterTests : IClassFixture<CrownApiFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CrownApiFactory _factory;

    public BrigadeRatingListWorkshopFilterTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Lists_FilterByWorkshopAndBrigade()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);

        var a = await CreateBrigadeAsync(client, "wsf1", "981", "Цех-Ф1");
        var b = await CreateBrigadeAsync(client, "wsf2", "982", "цех-ф1");
        var other = await CreateBrigadeAsync(client, "wsf3", "983", "Цех-Ф2");
        var date = new DateOnly(2026, 6, 15);

        await CreateInspectionAsync(client, a, date);
        await CreateInspectionAsync(client, b, date);
        await CreateInspectionAsync(client, other, date);
        await CreateStoppageAsync(client, a, date);
        await CreateStoppageAsync(client, other, date);
        await CreateVisitAsync(client, a, date);
        await CreateVisitAsync(client, other, date);

        var inspWs = await client.GetFromJsonAsync<BrigadeInspectionsPageResponse>(
            "/api/brigade-rating/inspections?kind=Pdk&from=2026-06-01&to=2026-06-30&workshop=" + Uri.EscapeDataString("Цех-Ф1"),
            Json);
        Assert.NotNull(inspWs);
        Assert.Equal(2, inspWs.Items.Count);
        Assert.All(inspWs.Items, x => Assert.Contains(x.BrigadeUserId, new[] { a, b }));

        var inspOne = await client.GetFromJsonAsync<BrigadeInspectionsPageResponse>(
            $"/api/brigade-rating/inspections?kind=Pdk&from=2026-06-01&to=2026-06-30&workshop={Uri.EscapeDataString("Цех-Ф1")}&brigadeUserId={a}",
            Json);
        Assert.NotNull(inspOne);
        Assert.Equal(a, Assert.Single(inspOne.Items).BrigadeUserId);

        var stops = await client.GetFromJsonAsync<BrigadeStoppagesPageResponse>(
            "/api/brigade-rating/stoppages?from=2026-06-01&to=2026-06-30&workshop=" + Uri.EscapeDataString("цех-ф1"),
            Json);
        Assert.NotNull(stops);
        Assert.Equal(a, Assert.Single(stops.Items).BrigadeUserId);

        var visits = await client.GetFromJsonAsync<SupervisorVisitsPageResponse>(
            "/api/brigade-rating/supervisor-summary?from=2026-06-01&to=2026-06-30&workshop=" + Uri.EscapeDataString("Цех-Ф2"),
            Json);
        Assert.NotNull(visits);
        Assert.Equal(other, Assert.Single(visits.Items).BrigadeUserId);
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

    private static async Task<Guid> CreateBrigadeAsync(HttpClient client, string userName, string number, string workshop)
    {
        var response = await client.PostAsJsonAsync("/api/users", new SaveUserRequest
        {
            UserName = userName,
            Password = "Brigade123",
            DisplayName = $"Бригада {number}",
            Role = "Brigade",
            BrigadeNumber = number,
            BrigadeWorkshop = workshop,
            IsActive = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<UserListItemResponse>(Json);
        Assert.NotNull(user);
        return user.Id;
    }

    private static async Task CreateInspectionAsync(HttpClient client, Guid brigadeId, DateOnly date)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/inspections",
            new SaveBrigadeInspectionRequest
            {
                Kind = BrigadeInspectionKind.Pdk,
                ReportDate = date,
                BrigadeUserId = brigadeId,
                CheckerName = "Проверяющий Тест",
                Remarks = []
            },
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"Ожидали 201, получили {(int)response.StatusCode}: {body}");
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

    private static async Task CreateVisitAsync(HttpClient client, Guid brigadeId, DateOnly date)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/supervisor-summary",
            new SaveSupervisorVisitRequest
            {
                BrigadeUserId = brigadeId,
                WellNumber = "12",
                VisitDate = date,
                SupervisorName = "Супервайзер Тест",
                Violations = []
            },
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created,
            $"Ожидали 200/201, получили {(int)response.StatusCode}: {body}");
    }
}
