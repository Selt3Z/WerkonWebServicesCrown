using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crown.Contracts.Auth;
using Crown.Contracts.BrigadeRating;
using Crown.Domain.Entities;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

/// <summary>Проверка без пунктов акта: создание, удаление последнего нарушения, учёт в рейтинге.</summary>
public sealed class BrigadeInspectionOptionalRemarksTests : IClassFixture<CrownApiFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CrownApiFactory _factory;

    public BrigadeInspectionOptionalRemarksTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Create_WithoutRemarks_SucceedsAndAppearsInList()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "901");

        var created = await CreateInspectionAsync(client, brigadeId, remarks: []);
        Assert.Equal(0, created.RemarkCount);
        Assert.Empty(created.Remarks);

        var page = await client.GetFromJsonAsync<BrigadeInspectionsPageResponse>(
            $"/api/brigade-rating/inspections?kind=Pdk&from=2000-01-01&to=2099-12-31&brigadeUserId={brigadeId}",
            Json);
        Assert.NotNull(page);
        var row = Assert.Single(page.Items);
        Assert.Equal(created.Id, row.Id);
        Assert.Equal(0, row.RemarkCount);
        Assert.Empty(row.RemarkTexts);
    }

    [Fact]
    public async Task DeleteLastRemark_KeepsInspectionWithoutViolations()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "902");

        var created = await CreateInspectionAsync(
            client,
            brigadeId,
            remarks:
            [
                new SaveInspectionRemarkRequest
                {
                    Text = "Нет ограждения",
                    IsManual = true
                }
            ]);
        Assert.Equal(1, created.RemarkCount);

        var update = await client.PutAsJsonAsync(
            $"/api/brigade-rating/inspections/{created.Id}",
            InspectionPayload(brigadeId, remarks: []),
            Json);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var saved = await update.Content.ReadFromJsonAsync<BrigadeInspectionDetailResponse>(Json);
        Assert.NotNull(saved);
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(0, saved.RemarkCount);
        Assert.Empty(saved.Remarks);

        var get = await client.GetFromJsonAsync<BrigadeInspectionDetailResponse>(
            $"/api/brigade-rating/inspections/{created.Id}",
            Json);
        Assert.NotNull(get);
        Assert.Equal(0, get.RemarkCount);
        Assert.Empty(get.Remarks);
    }

    [Fact]
    public async Task Dashboard_CountsInspectionWithoutRemarks()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "903");

        var before = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?from=2000-01-01&to=2099-12-31",
            Json);
        Assert.NotNull(before);

        await CreateInspectionAsync(client, brigadeId, remarks: []);

        var after = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?from=2000-01-01&to=2099-12-31",
            Json);
        Assert.NotNull(after);
        Assert.Equal(before.InspectionCount + 1, after.InspectionCount);
        // Нарушений нет — ClaimCount не растёт от пустой проверки.
        Assert.Equal(before.ClaimCount, after.ClaimCount);

        var rank = Assert.Single(after.BrigadeRanking, x => x.BrigadeUserId == brigadeId);
        Assert.Equal(1, rank.InspectionCount);
        Assert.Equal(0, rank.ClaimCount);
    }

    [Fact]
    public async Task RemarkResolved_SavesAndCountsInDashboard()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "904");

        var created = await CreateInspectionAsync(
            client,
            brigadeId,
            remarks:
            [
                new SaveInspectionRemarkRequest { Text = "Открытое", IsManual = true, IsResolved = false },
                new SaveInspectionRemarkRequest { Text = "Закрытое", IsManual = true, IsResolved = true }
            ]);
        Assert.Equal(2, created.Remarks.Count);
        Assert.Contains(created.Remarks, r => r.Text == "Закрытое" && r.IsResolved);
        Assert.Contains(created.Remarks, r => r.Text == "Открытое" && !r.IsResolved);

        var dash = await client.GetFromJsonAsync<BrigadeRatingDashboardResponse>(
            "/api/brigade-rating/dashboard?from=2000-01-01&to=2099-12-31",
            Json);
        Assert.NotNull(dash);
        var rank = Assert.Single(dash.BrigadeRanking, x => x.BrigadeUserId == brigadeId);
        Assert.Equal(2, rank.ClaimCount);
        Assert.Equal(1, rank.ResolvedClaimCount);
        Assert.Equal(1, rank.UnresolvedClaimCount);

        var page = await client.GetFromJsonAsync<BrigadeInspectionsPageResponse>(
            $"/api/brigade-rating/inspections?kind=Pdk&from=2000-01-01&to=2099-12-31&brigadeUserId={brigadeId}",
            Json);
        Assert.NotNull(page);
        var row = Assert.Single(page.Items);
        Assert.Equal(2, row.RemarkCount);
        Assert.Equal(1, row.UnresolvedRemarkCount);

        var open = Assert.Single(created.Remarks, r => !r.IsResolved);
        var patch = await client.PatchAsJsonAsync(
            $"/api/brigade-rating/inspections/remarks/{open.Id}/resolved",
            new SetRemarkResolvedRequest { IsResolved = true },
            Json);
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

        var after = await client.GetFromJsonAsync<BrigadeInspectionDetailResponse>(
            $"/api/brigade-rating/inspections/{created.Id}",
            Json);
        Assert.NotNull(after);
        Assert.Equal(0, after.UnresolvedRemarkCount);
        Assert.All(after.Remarks, r => Assert.True(r.IsResolved));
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

    private static async Task<BrigadeInspectionDetailResponse> CreateInspectionAsync(
        HttpClient client,
        Guid brigadeId,
        List<SaveInspectionRemarkRequest> remarks)
    {
        var response = await client.PostAsJsonAsync(
            "/api/brigade-rating/inspections",
            InspectionPayload(brigadeId, remarks),
            Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(
            response.StatusCode == HttpStatusCode.Created,
            $"Ожидали 201, получили {(int)response.StatusCode}: {body}");
        var created = JsonSerializer.Deserialize<BrigadeInspectionDetailResponse>(body, Json);
        Assert.NotNull(created);
        return created;
    }

    private static SaveBrigadeInspectionRequest InspectionPayload(
        Guid brigadeId,
        List<SaveInspectionRemarkRequest> remarks) => new()
    {
        Kind = BrigadeInspectionKind.Pdk,
        ReportDate = new DateOnly(2026, 6, 15),
        BrigadeUserId = brigadeId,
        CheckerName = "Проверяющий Тест",
        Remarks = remarks
    };
}
