using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crown.Contracts.Auth;
using Crown.Contracts.DepartmentPermissions;
using Crown.Contracts.Documentation;
using Crown.Contracts.ExecutorAccess;
using Crown.Contracts.Requests;
using Crown.Infrastructure.Audit;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Crown.Tests.Integration;

public sealed class AccessAndFilterTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task NewBrigade_GetsWorkshopFlagsAndDocumentation()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var first = await CreateBrigadeAsync(admin, "ws1a", "91", "Цех-А");
        var set = await admin.PutAsJsonAsync("/api/department-permissions", new UpdateDepartmentPermissionsRequest
        {
            Users =
            [
                new DepartmentPermissionUserToggle
                {
                    UserId = first,
                    CanViewTransport = true,
                    CanViewWarehouse = true,
                    CanViewBrigadeRating = true,
                    DocumentationEnabled = true
                }
            ]
        });
        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);

        var libResp = await admin.PostAsJsonAsync("/api/documentation/libraries", new CreateDocumentationLibraryRequest { Name = "Каталог цеха" });
        Assert.True(libResp.IsSuccessStatusCode, await libResp.Content.ReadAsStringAsync());
        var lib = (await libResp.Content.ReadFromJsonAsync<DocumentationLibraryResponse>(Json))!;
        var members = await admin.PutAsJsonAsync($"/api/documentation/libraries/{lib.Id}/members", new UpdateLibraryMembersRequest
        {
            Members = [new LibraryMemberToggle { UserId = first, CanWrite = true }]
        });
        Assert.True(members.IsSuccessStatusCode, await members.Content.ReadAsStringAsync());

        var second = await CreateBrigadeAsync(admin, "ws1b", "92", "цех-а");
        using var brigade = factory.CreateClient();
        await LoginAsync(brigade, "ws1b", "Brigade123");
        var me = await brigade.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Json);
        Assert.NotNull(me);
        Assert.True(me.CanViewTransport);
        Assert.True(me.CanViewWarehouse);
        Assert.True(me.CanViewBrigadeRating);
        Assert.True(me.DocumentationEnabled);
        Assert.False(me.CanViewSummary);

        var libraries = await brigade.GetFromJsonAsync<List<DocumentationLibraryResponse>>("/api/documentation/libraries", Json);
        Assert.Contains(libraries!, x => x.Id == lib.Id && x.CanWrite);

        // Бригада из другого цеха права не получает.
        var other = await CreateBrigadeAsync(admin, "ws2a", "93", "Цех-Б");
        using var otherClient = factory.CreateClient();
        await LoginAsync(otherClient, "ws2a", "Brigade123");
        var otherMe = await otherClient.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Json);
        Assert.False(otherMe!.CanViewTransport);
        var otherLibs = await otherClient.GetFromJsonAsync<List<DocumentationLibraryResponse>>("/api/documentation/libraries", Json);
        Assert.DoesNotContain(otherLibs!, x => x.Id == lib.Id);
        Assert.NotEqual(Guid.Empty, other);
        Assert.NotEqual(second, first);
    }

    [Fact]
    public async Task Requests_WorkshopFilter_AndCapitalizedBody()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        var executorId = await ExecutorIdAsync(factory);
        var brigadeId = await CreateBrigadeAsync(admin, "flt1", "94", "Цех-Ф");

        var created = await admin.PostAsJsonAsync("/api/requests", new
        {
            phone = "+79001234567",
            body = "  нужен насос",
            dueAt = DateTimeOffset.UtcNow.AddDays(1),
            initiatorUserId = brigadeId,
            executorUserId = executorId,
            isUrgent = true
        });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var id = (await created.Content.ReadFromJsonAsync<Created>(Json))!.Id;
        var card = await admin.GetFromJsonAsync<JsonElement>($"/api/requests/{id}");
        Assert.Equal("Нужен насос", card.GetProperty("body").GetString());

        var workshops = await admin.GetFromJsonAsync<List<string>>("/api/requests/workshops", Json);
        Assert.Contains("Цех-Ф", workshops!);

        var hit = await admin.GetFromJsonAsync<Paged>("/api/requests?workshop=" + Uri.EscapeDataString("цех-ф"), Json);
        Assert.Contains(hit!.Items, x => x.Id == id);
        var miss = await admin.GetFromJsonAsync<Paged>("/api/requests?workshop=" + Uri.EscapeDataString("Цех-Нет"), Json);
        Assert.DoesNotContain(miss!.Items, x => x.Id == id);

        using var dept = factory.CreateClient();
        await LoginAsync(dept, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);
        Assert.Empty((await dept.GetFromJsonAsync<List<string>>("/api/requests/workshops", Json))!);
    }

    [Fact]
    public async Task ExecutorAccess_LimitsAssigneesAndCreate()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        var allowedId = await ExecutorIdAsync(factory);
        var blocked = await admin.PostAsJsonAsync("/api/users", new SaveUserRequest
        {
            UserName = "dept2",
            Password = "Dept123!",
            DisplayName = "Второй отдел",
            Role = "Department",
            IsActive = true
        });
        Assert.Equal(HttpStatusCode.Created, blocked.StatusCode);
        var blockedId = (await blocked.Content.ReadFromJsonAsync<UserListItemResponse>(Json))!.Id;
        var brigadeId = await CreateBrigadeAsync(admin, "acc1", "95", "Цех-Д");

        var save = await admin.PutAsJsonAsync("/api/executor-access", new UpdateExecutorAccessRequest
        {
            Users = [new UpdateExecutorAccessRow { UserId = brigadeId, ExecutorIds = [allowedId] }]
        });
        Assert.Equal(HttpStatusCode.NoContent, save.StatusCode);

        using var brigade = factory.CreateClient();
        await LoginAsync(brigade, "acc1", "Brigade123");
        var assignees = await brigade.GetFromJsonAsync<List<RequestAssigneeResponse>>($"/api/requests/assignees?forUserId={brigadeId}", Json);
        Assert.Contains(assignees!, x => x.Id == allowedId);
        Assert.DoesNotContain(assignees!, x => x.Id == blockedId);

        var denied = await brigade.PostAsJsonAsync("/api/requests", new
        {
            phone = "+79001234567",
            body = "Заявка",
            dueAt = DateTimeOffset.UtcNow.AddDays(1),
            executorUserId = blockedId,
            isUrgent = true
        });
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Contains("executor_not_allowed", await denied.Content.ReadAsStringAsync());

        var ok = await brigade.PostAsJsonAsync("/api/requests", new
        {
            phone = "+79001234567",
            body = "Заявка",
            dueAt = DateTimeOffset.UtcNow.AddDays(1),
            executorUserId = allowedId,
            isUrgent = true
        });
        Assert.True(ok.IsSuccessStatusCode, await ok.Content.ReadAsStringAsync());

        // Бригаде каталог услуг закрыт на запись, чтение для подачи заявки остаётся.
        var catalogWrite = await brigade.PostAsJsonAsync("/api/catalog-parts", new { name = "Услуга", defaultUnit = "шт" });
        Assert.Equal(HttpStatusCode.Forbidden, catalogWrite.StatusCode);

        var access = await admin.GetFromJsonAsync<ExecutorAccessResponse>("/api/executor-access", Json);
        Assert.DoesNotContain(access!.Users, x => x.Role == "Administrator");

        var none = await admin.PutAsJsonAsync("/api/executor-access", new UpdateExecutorAccessRequest
        {
            Users = [new UpdateExecutorAccessRow { UserId = brigadeId, ExecutorIds = [] }]
        });
        Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);
        var afterNone = await admin.GetFromJsonAsync<ExecutorAccessResponse>("/api/executor-access", Json);
        var row = afterNone!.Users.Single(x => x.UserId == brigadeId);
        Assert.True(row.Restricted);
        Assert.Empty(row.ExecutorIds);
        var noneAssignees = await brigade.GetFromJsonAsync<List<RequestAssigneeResponse>>($"/api/requests/assignees?forUserId={brigadeId}", Json);
        Assert.Empty(noneAssignees!);
    }

    [Fact]
    public async Task RejectAndReturn_RequireDetailedComment()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        var executorId = await ExecutorIdAsync(factory);
        var brigadeId = await CreateBrigadeAsync(admin, "cmt1", "96", "Цех-К");

        async Task<long> CreateAsync()
        {
            var created = await admin.PostAsJsonAsync("/api/requests", new
            {
                phone = "+79001234567",
                body = "Нужен насос",
                dueAt = DateTimeOffset.UtcNow.AddDays(1),
                initiatorUserId = brigadeId,
                executorUserId = executorId,
                isUrgent = true
            });
            Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
            return (await created.Content.ReadFromJsonAsync<Created>(Json))!.Id;
        }

        var rejectId = await CreateAsync();
        var shortReject = await admin.PostAsJsonAsync($"/api/requests/{rejectId}/transition", new
        {
            action = "reject",
            executorComment = "коротко"
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortReject.StatusCode);
        Assert.Contains("comment_too_short", await shortReject.Content.ReadAsStringAsync());

        var reject = await admin.PostAsJsonAsync($"/api/requests/{rejectId}/transition", new
        {
            action = "reject",
            executorComment = "Нет свободной бригады на эту дату"
        });
        Assert.True(reject.IsSuccessStatusCode, await reject.Content.ReadAsStringAsync());

        var returnId = await CreateAsync();
        var shortReturn = await admin.PostAsJsonAsync($"/api/requests/{returnId}/transition", new
        {
            action = "return",
            executorComment = "мало"
        });
        Assert.Equal(HttpStatusCode.BadRequest, shortReturn.StatusCode);

        var returned = await admin.PostAsJsonAsync($"/api/requests/{returnId}/transition", new
        {
            action = "return",
            executorComment = "Уточните скважину и объём работ"
        });
        Assert.True(returned.IsSuccessStatusCode, await returned.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AccessSaves_DoNotFloodAuditJournal()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var first = await CreateBrigadeAsync(admin, "aud1", "81", "Цех-Ж");
        var second = await CreateBrigadeAsync(admin, "aud2", "82", "Цех-Ж");

        var list = await admin.GetFromJsonAsync<List<DepartmentPermissionUserResponse>>("/api/department-permissions", Json);
        Assert.NotNull(list);
        var payload = new UpdateDepartmentPermissionsRequest
        {
            Users = list.Select(ToToggle).ToList()
        };

        var beforeNoop = await CountUserUpdatesAsync(factory);
        var noop = await admin.PutAsJsonAsync("/api/department-permissions", payload);
        Assert.Equal(HttpStatusCode.NoContent, noop.StatusCode);
        Assert.Equal(beforeNoop, await CountUserUpdatesAsync(factory));

        var one = payload.Users.Single(x => x.UserId == first);
        one.CanViewTransport = !one.CanViewTransport;
        var beforeOne = await CountUserUpdatesAsync(factory);
        var onePut = await admin.PutAsJsonAsync("/api/department-permissions", payload);
        Assert.Equal(HttpStatusCode.NoContent, onePut.StatusCode);
        Assert.Equal(beforeOne + 1, await CountUserUpdatesAsync(factory));

        // Галочка на двух бригадах — одна строка журнала, не по записи на каждого.
        foreach (var id in new[] { first, second })
        {
            payload.Users.Single(x => x.UserId == id).CanViewWarehouse = true;
        }

        var beforeBulk = await CountAuditAsync(factory);
        var bulk = await admin.PutAsJsonAsync("/api/department-permissions", payload);
        Assert.Equal(HttpStatusCode.NoContent, bulk.StatusCode);
        var bulkRows = await AuditSinceAsync(factory, beforeBulk);
        Assert.Single(bulkRows);
        Assert.Contains("Массовое изменение прав пользователей: 2", bulkRows[0].Summary);

        var libResp = await admin.PostAsJsonAsync("/api/documentation/libraries", new CreateDocumentationLibraryRequest { Name = "Каталог аудита" });
        Assert.True(libResp.IsSuccessStatusCode, await libResp.Content.ReadAsStringAsync());
        var lib = (await libResp.Content.ReadFromJsonAsync<DocumentationLibraryResponse>(Json))!;
        var membersBody = new UpdateLibraryMembersRequest
        {
            Members =
            [
                new LibraryMemberToggle { UserId = first, CanWrite = true },
                new LibraryMemberToggle { UserId = second, CanWrite = false }
            ]
        };
        var beforeDocs = await CountAuditAsync(factory);
        var members = await admin.PutAsJsonAsync($"/api/documentation/libraries/{lib.Id}/members", membersBody);
        Assert.True(members.IsSuccessStatusCode, await members.Content.ReadAsStringAsync());
        var docsAgain = await admin.PutAsJsonAsync($"/api/documentation/libraries/{lib.Id}/members", membersBody);
        Assert.True(docsAgain.IsSuccessStatusCode, await docsAgain.Content.ReadAsStringAsync());
        Assert.True(await CountAuditAsync(factory) - beforeDocs < 2);

        var access = await admin.GetFromJsonAsync<ExecutorAccessResponse>("/api/executor-access", Json);
        Assert.NotNull(access);
        var accessBody = new UpdateExecutorAccessRequest
        {
            Users = access.Users.Select(u => new UpdateExecutorAccessRow
            {
                UserId = u.UserId,
                ExecutorIds = u.Restricted ? u.ExecutorIds : access.Executors.Select(x => x.Id).ToList()
            }).ToList()
        };
        var beforeExec = await CountAuditAsync(factory);
        var execPut = await admin.PutAsJsonAsync("/api/executor-access", accessBody);
        Assert.Equal(HttpStatusCode.NoContent, execPut.StatusCode);
        Assert.Equal(beforeExec, await CountAuditAsync(factory));
    }

    private static DepartmentPermissionUserToggle ToToggle(DepartmentPermissionUserResponse u) => new()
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
        CanFillTimesheet = u.CanFillTimesheet,
        CanManageTimesheets = u.CanManageTimesheets,
        CanViewBrigadeRating = u.CanViewBrigadeRating,
        CanOperateBrigadeRating = u.CanOperateBrigadeRating,
        DocumentationEnabled = u.DocumentationEnabled
    };

    private static async Task<int> CountUserUpdatesAsync(CrownApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AuditLogEntries.CountAsync(x =>
            x.EntityType == AuditEntityTypes.User && x.Action == AuditActions.Updated);
    }

    private static async Task<int> CountAuditAsync(CrownApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.AuditLogEntries.CountAsync();
    }

    private static async Task<List<Crown.Domain.Entities.AuditLogEntry>> AuditSinceAsync(CrownApiFactory factory, int before)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var all = await db.AuditLogEntries.OrderBy(x => x.OccurredAtUtc).ThenBy(x => x.Id).ToListAsync();
        return all.Skip(before).ToList();
    }

    private static async Task<Guid> ExecutorIdAsync(CrownApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var dept = (await users.FindByNameAsync(CrownApiFactory.DepartmentUserName))!;
        dept.CanBeExecutor = true;
        Assert.True((await users.UpdateAsync(dept)).Succeeded);
        return dept.Id;
    }

    private static async Task<Guid> CreateBrigadeAsync(HttpClient client, string login, string number, string workshop)
    {
        var response = await client.PostAsJsonAsync("/api/users", new SaveUserRequest
        {
            UserName = login,
            Password = "Brigade123",
            DisplayName = "Бригада " + number,
            Role = "Brigade",
            BrigadeNumber = number,
            BrigadeWorkshop = workshop,
            IsActive = true
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserListItemResponse>(Json))!.Id;
    }

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new { userName, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private sealed class Created
    {
        public long Id { get; set; }
    }

    private sealed class Paged
    {
        public List<Item> Items { get; set; } = [];
    }

    private sealed class Item
    {
        public long Id { get; set; }
    }
}
