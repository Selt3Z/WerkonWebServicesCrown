using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Crown.Contracts.BrigadeRating;

namespace Crown.Tests.Integration;

/// <summary>
/// Живой Postgres через локальный стек :8088. InMemory не ловит UPDATE вместо INSERT
/// у нового нарушения с заранее заданным Guid.
/// </summary>
public sealed class SupervisorSummaryPostgresUpdateTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task LivePostgres_AddReplaceAndDeleteViolations_OnExistingVisit()
    {
        using var handler = new HttpClientHandler { AllowAutoRedirect = false, UseCookies = true };
        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:8088/") };

        if (!await IsLiveAsync(client))
        {
            return;
        }

        var login = await client.PostAsJsonAsync("api/auth/login", new
        {
            userName = "admin",
            password = "Admin123!"
        });
        if (login.StatusCode != HttpStatusCode.OK)
        {
            return;
        }

        var brigades = await client.GetFromJsonAsync<List<BrigadePick>>("api/brigade-rating/brigades", Json);
        Assert.NotNull(brigades);
        Assert.NotEmpty(brigades);
        var brigadeId = brigades[0].Id;
        var well = "SVPG-" + Guid.NewGuid().ToString("N")[..8];
        Guid? visitId = null;

        try
        {
            var createdResp = await client.PostAsJsonAsync(
                "api/brigade-rating/supervisor-summary",
                Payload(brigadeId, well, []),
                Json);
            var createdBody = await createdResp.Content.ReadAsStringAsync();
            Assert.True(createdResp.StatusCode == HttpStatusCode.OK, createdBody);
            var created = JsonSerializer.Deserialize<SupervisorVisitDetailResponse>(createdBody, Json);
            Assert.NotNull(created);
            visitId = created.Id;
            Assert.Equal(0, created.ViolationCount);

            var addResp = await client.PutAsJsonAsync(
                $"api/brigade-rating/supervisor-summary/{created.Id}",
                Payload(
                    brigadeId,
                    well,
                    [
                        new SaveSupervisorViolationRequest
                        {
                            ViolationTypeText = "SVPG нарушение",
                            IsManual = true
                        }
                    ]),
                Json);
            var addBody = await addResp.Content.ReadAsStringAsync();
            Assert.True(addResp.StatusCode == HttpStatusCode.OK, addBody);
            var added = JsonSerializer.Deserialize<SupervisorVisitDetailResponse>(addBody, Json);
            Assert.NotNull(added);
            Assert.Equal(1, added.ViolationCount);

            var replaceResp = await client.PutAsJsonAsync(
                $"api/brigade-rating/supervisor-summary/{created.Id}",
                Payload(
                    brigadeId,
                    well,
                    [
                        new SaveSupervisorViolationRequest
                        {
                            ViolationTypeText = "SVPG замена",
                            IsManual = true,
                            PenaltyHours = 3
                        }
                    ]),
                Json);
            var replaceBody = await replaceResp.Content.ReadAsStringAsync();
            Assert.True(replaceResp.StatusCode == HttpStatusCode.OK, replaceBody);
            var replaced = JsonSerializer.Deserialize<SupervisorVisitDetailResponse>(replaceBody, Json);
            Assert.NotNull(replaced);
            var row = Assert.Single(replaced.Violations);
            Assert.Equal("SVPG замена", row.ViolationTypeText);
            Assert.Equal(3, row.PenaltyHours);

            var clearResp = await client.PutAsJsonAsync(
                $"api/brigade-rating/supervisor-summary/{created.Id}",
                Payload(brigadeId, well, []),
                Json);
            var clearBody = await clearResp.Content.ReadAsStringAsync();
            Assert.True(clearResp.StatusCode == HttpStatusCode.OK, clearBody);
            var cleared = JsonSerializer.Deserialize<SupervisorVisitDetailResponse>(clearBody, Json);
            Assert.NotNull(cleared);
            Assert.Equal(created.Id, cleared.Id);
            Assert.Equal(0, cleared.ViolationCount);
            Assert.Empty(cleared.Violations);
        }
        finally
        {
            if (visitId is Guid id)
            {
                await client.DeleteAsync($"api/brigade-rating/supervisor-summary/{id}");
            }
        }
    }

    private static async Task<bool> IsLiveAsync(HttpClient client)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var health = await client.GetAsync("health", cts.Token);
            return health.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static SaveSupervisorVisitRequest Payload(
        Guid brigadeId,
        string well,
        List<SaveSupervisorViolationRequest> violations) => new()
    {
        BrigadeUserId = brigadeId,
        WellNumber = well,
        VisitDate = DateOnly.FromDateTime(DateTime.Today),
        SupervisorName = "SVPG тест",
        Violations = violations
    };

    private sealed class BrigadePick
    {
        public Guid Id { get; set; }
    }
}
