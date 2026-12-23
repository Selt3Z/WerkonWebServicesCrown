using System.Net;
using System.Net.Http.Json;
using Crown.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Crown.Tests.Integration;

public sealed class UnseenRequestsLampTests
{
    [Fact]
    public async Task Unseen_TrueForExecutorOnly_FalseAfterOpeningCard()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        using var executor = factory.CreateClient();
        await LoginAsync(executor, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);

        Guid adminId;
        Guid executorId;
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            adminId = (await users.FindByNameAsync(CrownApiFactory.AdminUserName))!.Id;
            var dept = (await users.FindByNameAsync(CrownApiFactory.DepartmentUserName))!;
            dept.CanBeExecutor = true;
            Assert.True((await users.UpdateAsync(dept)).Succeeded);
            executorId = dept.Id;
        }

        Assert.False(await executor.GetFromJsonAsync<bool>("/api/requests/unseen"));

        var created = await admin.PostAsJsonAsync("/api/requests", new
        {
            phone = "+79001234567",
            body = "Нужен насос",
            dueAt = DateTimeOffset.UtcNow.AddDays(1),
            initiatorUserId = adminId,
            executorUserId = executorId
        });
        Assert.True(created.IsSuccessStatusCode, await created.Content.ReadAsStringAsync());
        var id = (await created.Content.ReadFromJsonAsync<Created>())!.Id;

        Assert.True(await executor.GetFromJsonAsync<bool>("/api/requests/unseen"));
        // Инициатору лампочка не положена.
        Assert.False(await admin.GetFromJsonAsync<bool>("/api/requests/unseen"));

        Assert.Equal(HttpStatusCode.OK, (await executor.GetAsync($"/api/requests/{id}")).StatusCode);
        Assert.False(await executor.GetFromJsonAsync<bool>("/api/requests/unseen"));
    }

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new { userName, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private sealed record Created(long Id);
}