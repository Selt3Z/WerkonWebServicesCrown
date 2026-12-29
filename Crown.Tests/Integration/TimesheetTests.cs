using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crown.Contracts.Auth;
using Crown.Contracts.DepartmentPermissions;
using Crown.Contracts.Personnel;
using Crown.Contracts.Timesheet;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

/// <summary>Табель: первичная отметка, правка мастера с комментарием, свободная правка распорядителя.</summary>
public sealed class TimesheetTests : IClassFixture<CrownApiFactory>
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    private readonly CrownApiFactory _factory;

    public TimesheetTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Master_FirstMark_Saves_ChangeWithoutLongComment_Rejected()
    {
        using var admin = CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        var brigadeId = await CreateBrigadeAsync(admin, "931");
        await GrantTimesheetAsync(admin, brigadeId, fill: true, manage: false);
        var person = await CreatePersonAsync(admin, brigadeId, "Мастер Тестов", "Мастер", "Т-1");

        using var master = CreateClient();
        await LoginAsync(master, "brigade931", "Brigade123");

        var first = await master.PutAsJsonAsync("/api/timesheet", new SaveTimesheetRequest
        {
            Year = 2026,
            Month = 12,
            Marks = [new SaveTimesheetMark { PersonId = person.Id, Day = 3, Code = "1" }]
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var shortComment = await master.PutAsJsonAsync("/api/timesheet", new SaveTimesheetRequest
        {
            Year = 2026,
            Month = 12,
            Marks = [new SaveTimesheetMark { PersonId = person.Id, Day = 3, Code = "2", Comment = "ошибка" }]
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortComment.StatusCode);

        var ok = await master.PutAsJsonAsync("/api/timesheet", new SaveTimesheetRequest
        {
            Year = 2026,
            Month = 12,
            Marks =
            [
                new SaveTimesheetMark
                {
                    PersonId = person.Id,
                    Day = 3,
                    Code = "2",
                    Comment = "Был не в дневную, а в ночную смену"
                }
            ]
        });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var sheet = await ok.Content.ReadFromJsonAsync<TimesheetMonthResponse>(Json);
        Assert.NotNull(sheet);
        var row = Assert.Single(sheet.People);
        Assert.Equal("Т-1", row.TabNumber);
        Assert.Equal("2", Assert.Single(row.Days).Code);
        Assert.Contains(sheet.Changes, c => c.Comment != null && c.Comment.Contains("ночную"));
    }

    [Fact]
    public async Task Dispatcher_ChangesSavedMark_WithoutComment()
    {
        using var admin = CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        var brigadeId = await CreateBrigadeAsync(admin, "932");
        var person = await CreatePersonAsync(admin, brigadeId, "Бурильщик Тестов", "Бурильщик", null);

        var first = await admin.PutAsJsonAsync("/api/timesheet", new SaveTimesheetRequest
        {
            OwnerUserId = brigadeId,
            Year = 2026,
            Month = 12,
            Marks = [new SaveTimesheetMark { PersonId = person.Id, Day = 4, Code = "1" }]
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var changed = await admin.PutAsJsonAsync("/api/timesheet", new SaveTimesheetRequest
        {
            OwnerUserId = brigadeId,
            Year = 2026,
            Month = 12,
            Marks = [new SaveTimesheetMark { PersonId = person.Id, Day = 4, Code = "ДП" }]
        });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var sheet = await changed.Content.ReadFromJsonAsync<TimesheetMonthResponse>(Json);
        Assert.NotNull(sheet);
        Assert.Equal("ДП", Assert.Single(Assert.Single(sheet.People).Days).Code);
    }

    private HttpClient CreateClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static async Task LoginAsync(HttpClient client, string user, string password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new { userName = user, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task WithoutTimesheetFlag_Forbidden()
    {
        using var admin = CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        // Отдельный цех: новая бригада иначе копирует галочки соседей по цеху.
        await CreateBrigadeAsync(admin, "933", "Цех-без-табеля");

        using var master = CreateClient();
        await LoginAsync(master, "brigade933", "Brigade123");
        var denied = await master.GetAsync("/api/timesheet?year=2026&month=12");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private static async Task GrantTimesheetAsync(HttpClient admin, Guid userId, bool fill, bool manage)
    {
        var list = await admin.GetFromJsonAsync<List<DepartmentPermissionUserResponse>>("/api/department-permissions", Json);
        Assert.NotNull(list);
        var payload = new UpdateDepartmentPermissionsRequest
        {
            Users = list.Select(u => new DepartmentPermissionUserToggle
            {
                UserId = u.UserId,
                CanBeExecutor = u.CanBeExecutor,
                CanCreateTransportRequests = u.CanCreateTransportRequests,
                CanManageEquipment = u.CanManageEquipment,
                CanViewTransport = u.CanViewTransport,
                CanViewSpecialVehicles = u.CanViewSpecialVehicles,
                CanViewWarehouse = u.CanViewWarehouse,
                CanViewSummary = u.CanViewSummary,
                CanViewAllRequests = u.CanViewAllRequests,
                CanManageAllPersonnel = u.CanManageAllPersonnel,
                CanFillTimesheet = u.UserId == userId ? fill : u.CanFillTimesheet,
                CanManageTimesheets = u.UserId == userId ? manage : u.CanManageTimesheets,
                CanViewBrigadeRating = u.CanViewBrigadeRating,
                CanOperateBrigadeRating = u.CanOperateBrigadeRating,
                DocumentationEnabled = u.DocumentationEnabled
            }).ToList()
        };
        var put = await admin.PutAsJsonAsync("/api/department-permissions", payload);
        Assert.Equal(HttpStatusCode.NoContent, put.StatusCode);
    }

    private static async Task<Guid> CreateBrigadeAsync(HttpClient client, string number, string workshop = "ЦДНГ-1")
    {
        var response = await client.PostAsJsonAsync("/api/users", new SaveUserRequest
        {
            UserName = $"brigade{number}",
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

    private static async Task<PersonnelPersonResponse> CreatePersonAsync(
        HttpClient client, Guid ownerId, string name, string position, string? tab)
    {
        var response = await client.PostAsJsonAsync("/api/personnel", new SavePersonnelPersonRequest
        {
            OwnerUserId = ownerId,
            FullName = name,
            Position = position,
            TabNumber = tab,
            IsActive = true
        });
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, body);
        var person = JsonSerializer.Deserialize<PersonnelPersonResponse>(body, Json);
        Assert.NotNull(person);
        return person;
    }
}
