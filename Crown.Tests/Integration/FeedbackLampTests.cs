using System.Net;
using System.Net.Http.Json;

namespace Crown.Tests.Integration;

public sealed class FeedbackLampTests
{
    [Fact]
    public async Task Awaiting_TrueAfterNewReport_FalseAfterAdminReply_AdminOnly()
    {
        using var factory = new CrownApiFactory();
        using var admin = factory.CreateClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        using var user = factory.CreateClient();
        await LoginAsync(user, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);

        Assert.False(await admin.GetFromJsonAsync<bool>("/api/feedback/awaiting"));

        var created = await user.PostAsJsonAsync("/api/feedback", new { body = "Не открывается склад" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<Created>())!.Id;

        Assert.True(await admin.GetFromJsonAsync<bool>("/api/feedback/awaiting"));
        Assert.Equal(HttpStatusCode.Forbidden, (await user.GetAsync("/api/feedback/awaiting")).StatusCode);

        await admin.PostAsJsonAsync($"/api/feedback/{id}/replies", new { body = "Исправили" });
        Assert.False(await admin.GetFromJsonAsync<bool>("/api/feedback/awaiting"));
    }

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new { userName, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private sealed record Created(Guid Id);
}
