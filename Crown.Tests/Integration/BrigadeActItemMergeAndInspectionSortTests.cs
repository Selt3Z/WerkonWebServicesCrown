using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crown.Contracts.Auth;
using Crown.Contracts.BrigadeRating;
using Crown.Domain.Entities;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

/// <summary>Список проверок по дате и слияние нескольких пунктов акта.</summary>
public sealed class BrigadeActItemMergeAndInspectionSortTests : IClassFixture<CrownApiFactory>
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CrownApiFactory _factory;

    public BrigadeActItemMergeAndInspectionSortTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task InspectionList_OrdersByReportDateDescending()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "srt1", "971");

        // Сначала более поздняя дата — у неё меньший номер. Если список шёл по номеру, старая была бы сверху.
        var newer = await CreateInspectionAsync(client, brigadeId, new DateOnly(2026, 8, 20));
        var older = await CreateInspectionAsync(client, brigadeId, new DateOnly(2026, 3, 1));

        var page = await client.GetFromJsonAsync<BrigadeInspectionsPageResponse>(
            $"/api/brigade-rating/inspections?kind=Pdk&from=2026-01-01&to=2026-12-31&brigadeUserId={brigadeId}",
            Json);
        Assert.NotNull(page);
        Assert.Equal(2, page.Items.Count);
        Assert.Equal(newer.Id, page.Items[0].Id);
        Assert.Equal(older.Id, page.Items[1].Id);
        Assert.True(older.SequenceNo > newer.SequenceNo);
    }

    [Fact]
    public async Task Merge_ThreeItems_RewritesUsagesToNewName()
    {
        using var client = CreateCookieClient();
        await LoginAdminAsync(client);
        var brigadeId = await CreateBrigadeAsync(client, "mrg1", "972");

        var a = await CreateActItemAsync(client, "Дубль А merge-test");
        var b = await CreateActItemAsync(client, "Дубль Б merge-test");
        var c = await CreateActItemAsync(client, "Дубль В merge-test");

        var stop = await client.PostAsJsonAsync("/api/brigade-rating/stoppages", new SaveBrigadeStoppageRequest
        {
            BrigadeUserId = brigadeId,
            ReportDate = new DateOnly(2026, 6, 15),
            StoppedByName = "Мастер Тест",
            StoppedAt = new TimeOnly(8, 0),
            RestartedAt = new TimeOnly(10, 0),
            WorkDescription = "Работа тест",
            IsWorkManual = true,
            Remarks =
            [
                new SaveStoppageRemarkRequest { ActItemId = a.Id, Text = a.Text, IsManual = false }
            ]
        }, Json);
        Assert.Equal(HttpStatusCode.Created, stop.StatusCode);

        var insp = await client.PostAsJsonAsync("/api/brigade-rating/inspections", new SaveBrigadeInspectionRequest
        {
            Kind = BrigadeInspectionKind.Pdk,
            ReportDate = new DateOnly(2026, 6, 16),
            BrigadeUserId = brigadeId,
            CheckerName = "Проверяющий Тест",
            Remarks =
            [
                new SaveInspectionRemarkRequest { ActItemId = b.Id, IsManual = false }
            ]
        }, Json);
        Assert.Equal(HttpStatusCode.Created, insp.StatusCode);

        var visit = await client.PostAsJsonAsync("/api/brigade-rating/supervisor-summary", new SaveSupervisorVisitRequest
        {
            BrigadeUserId = brigadeId,
            WellNumber = "12",
            VisitDate = new DateOnly(2026, 6, 17),
            SupervisorName = "Супервайзер Тест",
            Violations =
            [
                new SaveSupervisorViolationRequest { ActItemId = c.Id, IsManual = false }
            ]
        }, Json);
        Assert.True(visit.IsSuccessStatusCode, await visit.Content.ReadAsStringAsync());

        const string mergedName = "Общий пункт merge-test";
        var merge = await client.PostAsJsonAsync("/api/brigade-rating/act-items/merge", new MergeStoppageActItemsRequest
        {
            Ids = [a.Id, b.Id, c.Id],
            Text = mergedName
        }, Json);
        var mergeBody = await merge.Content.ReadAsStringAsync();
        Assert.True(merge.IsSuccessStatusCode, mergeBody);
        var merged = JsonSerializer.Deserialize<MergeStoppageActItemsResponse>(mergeBody, Json);
        Assert.NotNull(merged);
        Assert.Equal(mergedName, merged.Text);
        Assert.Equal(3, merged.MergedCount);
        Assert.Equal(3, merged.UsageUpdated);

        var list = await client.GetFromJsonAsync<StoppageActItemsListResponse>(
            "/api/brigade-rating/act-items?q=merge-test&take=50",
            Json);
        Assert.NotNull(list);
        var left = Assert.Single(list.Items);
        Assert.Equal(merged.Id, left.Id);
        Assert.Equal(mergedName, left.Text);
        Assert.Equal(3, left.UsageCount);

        var usages = await client.GetFromJsonAsync<List<StoppageActItemUsageResponse>>(
            $"/api/brigade-rating/act-items/{merged.Id}/usages",
            Json);
        Assert.NotNull(usages);
        Assert.Equal(3, usages.Count);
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

    private static async Task<Guid> CreateBrigadeAsync(HttpClient client, string userName, string number)
    {
        var response = await client.PostAsJsonAsync("/api/users", new SaveUserRequest
        {
            UserName = userName,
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

    private static async Task<StoppageActItemResponse> CreateActItemAsync(HttpClient client, string text)
    {
        var response = await client.PostAsJsonAsync("/api/brigade-rating/act-items", new SaveStoppageActItemRequest
        {
            Text = text,
            IsActive = true
        }, Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        var item = JsonSerializer.Deserialize<StoppageActItemResponse>(body, Json);
        Assert.NotNull(item);
        return item;
    }

    private static async Task<BrigadeInspectionDetailResponse> CreateInspectionAsync(
        HttpClient client,
        Guid brigadeId,
        DateOnly date)
    {
        var response = await client.PostAsJsonAsync("/api/brigade-rating/inspections", new SaveBrigadeInspectionRequest
        {
            Kind = BrigadeInspectionKind.Pdk,
            ReportDate = date,
            BrigadeUserId = brigadeId,
            CheckerName = "Проверяющий Тест",
            Remarks = []
        }, Json);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        var created = JsonSerializer.Deserialize<BrigadeInspectionDetailResponse>(body, Json);
        Assert.NotNull(created);
        return created;
    }
}
