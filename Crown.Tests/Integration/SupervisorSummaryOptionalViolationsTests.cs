using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crown.Contracts.Auth;
using Crown.Contracts.BrigadeRating;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

/// <summary>Сводка СВ без нарушений: создание, удаление последнего пункта, учёт визита в рейтинге.</summary>
public sealed class SupervisorSummaryOptionalViolationsTests : IClassFixture<CrownApiFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CrownApiFactory _factory;

    public SupervisorSummaryOptionalViolationsTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Create_WithoutViolations_SucceedsAndAppearsInList()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "911");

        var created = await CreateVisitAsync(client, brigadeId, violations: []);
        Assert.Equal(0, created.ViolationCount);
        Assert.Empty(created.Violations);
        Assert.Equal(0, created.TotalStopHours);
        Assert.Equal(0, created.TotalPenaltyHours);

        var page = await client.GetFromJsonAsync<SupervisorVisitsPageResponse>(
            $"/api/brigade-rating/supervisor-summary?from=2000-01-01&to=2099-12-31&brigadeUserId={brigadeId}",
            Json);
        Assert.NotNull(page);
        var row = Assert.Single(page.Items);
        Assert.Equal(created.Id, row.Id);
        Assert.Equal(0, row.ViolationCount);
    }

    [Fact]
    public async Task DeleteLastViolation_KeepsVisitWithoutViolations()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "912");

        var created = await CreateVisitAsync(
            client,
            brigadeId,
            violations:
            [
                new SaveSupervisorViolationRequest
                {
                    ViolationTypeText = "Нет ограждения",
                    IsManual = true
                }
            ]);
        Assert.Equal(1, created.ViolationCount);

        var update = await client.PutAsJsonAsync(
            $"/api/brigade-rating/supervisor-summary/{created.Id}",
            VisitPayload(brigadeId, violations: []),
            Json);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var saved = await update.Content.ReadFromJsonAsync<SupervisorVisitDetailResponse>(Json);
        Assert.NotNull(saved);
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(0, saved.ViolationCount);
        Assert.Empty(saved.Violations);

        var get = await client.GetFromJsonAsync<SupervisorVisitDetailResponse>(
            $"/api/brigade-rating/supervisor-summary/{created.Id}",
            Json);
        Assert.NotNull(get);
        Assert.Equal(0, get.ViolationCount);
        Assert.Empty(get.Violations);
    }

    [Fact]
    public async Task Update_AddsViolationToVisitWithoutViolations()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "914");

        var created = await CreateVisitAsync(client, brigadeId, violations: []);
        Assert.Equal(0, created.ViolationCount);

        var update = await client.PutAsJsonAsync(
            $"/api/brigade-rating/supervisor-summary/{created.Id}",
            VisitPayload(
                brigadeId,
                violations:
                [
                    new SaveSupervisorViolationRequest
                    {
                        ViolationTypeText = "Добавлено после создания",
                        IsManual = true
                    }
                ]),
            Json);
        var body = await update.Content.ReadAsStringAsync();
        Assert.True(
            update.StatusCode == HttpStatusCode.OK,
            $"Ожидали 200, получили {(int)update.StatusCode}: {body}");

        var saved = JsonSerializer.Deserialize<SupervisorVisitDetailResponse>(body, Json);
        Assert.NotNull(saved);
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(1, saved.ViolationCount);
        Assert.Equal("Добавлено после создания", Assert.Single(saved.Violations).ViolationTypeText);
    }

    [Fact]
    public async Task Update_ReplacesExistingViolationText()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "915");

        var created = await CreateVisitAsync(
            client,
            brigadeId,
            violations:
            [
                new SaveSupervisorViolationRequest
                {
                    ViolationTypeText = "Старый текст",
                    IsManual = true
                }
            ]);
        Assert.Equal(1, created.ViolationCount);

        var update = await client.PutAsJsonAsync(
            $"/api/brigade-rating/supervisor-summary/{created.Id}",
            VisitPayload(
                brigadeId,
                violations:
                [
                    new SaveSupervisorViolationRequest
                    {
                        ViolationTypeText = "Новый текст",
                        IsManual = true,
                        PenaltyHours = 2
                    }
                ]),
            Json);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var saved = await update.Content.ReadFromJsonAsync<SupervisorVisitDetailResponse>(Json);
        Assert.NotNull(saved);
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(1, saved.ViolationCount);
        var row = Assert.Single(saved.Violations);
        Assert.Equal("Новый текст", row.ViolationTypeText);
        Assert.Equal(2, row.PenaltyHours);
    }

    [Fact]
    public async Task Dashboard_CountsVisitWithoutViolations()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "913");

        var before = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?from=2000-01-01&to=2099-12-31",
            Json);
        Assert.NotNull(before);

        await CreateVisitAsync(client, brigadeId, violations: []);

        var after = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?from=2000-01-01&to=2099-12-31",
            Json);
        Assert.NotNull(after);
        Assert.Equal(before.InspectionCount + 1, after.InspectionCount);
        // Нарушений нет — ClaimCount не растёт от пустого визита.
        Assert.Equal(before.ClaimCount, after.ClaimCount);
        Assert.Equal(before.TotalHours, after.TotalHours);

        var rank = Assert.Single(after.BrigadeRanking, x => x.BrigadeUserId == brigadeId);
        Assert.Equal(1, rank.InspectionCount);
        Assert.Equal(0, rank.ClaimCount);
        Assert.Equal(0, rank.PenaltyCount);
        Assert.Equal(0, rank.PenaltyHours);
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

    private static async Task<SupervisorVisitDetailResponse> CreateVisitAsync(
        HttpClient client,
        Guid brigadeId,
        List<SaveSupervisorViolationRequest> violations)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/supervisor-summary",
            VisitPayload(brigadeId, violations),
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.OK,
            $"Ожидали 200, получили {(int)response.StatusCode}: {body}");
        var created = JsonSerializer.Deserialize<SupervisorVisitDetailResponse>(body, Json);
        Assert.NotNull(created);
        return created;
    }

    private static SaveSupervisorVisitRequest VisitPayload(
        Guid brigadeId,
        List<SaveSupervisorViolationRequest> violations) => new()
    {
        BrigadeUserId = brigadeId,
        WellNumber = "12",
        VisitDate = new DateOnly(2026, 6, 15),
        SupervisorName = "Супервайзер Тест",
        Violations = violations
    };
}
