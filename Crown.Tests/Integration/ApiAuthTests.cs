using System.Net;
using System.Net.Http.Json;
using Crown.Contracts.Auth;
using Crown.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Crown.Tests.Integration;

public sealed class ApiAuthTests : IClassFixture<CrownApiFactory>
{
    private readonly CrownApiFactory _factory;

    public ApiAuthTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Seed_CreatesAdminUser()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await users.FindByNameAsync(CrownApiFactory.AdminUserName);
        Assert.NotNull(admin);
        Assert.True(await users.CheckPasswordAsync(admin, CrownApiFactory.AdminPassword));
        Assert.True(await users.IsInRoleAsync(admin, AppRoles.Administrator));
    }

    [Fact]
    public async Task Login_AsAdmin_SetsAuthCookie_AndMeWorks()
    {
        using var client = CreateCookieClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            userName = CrownApiFactory.AdminUserName,
            password = CrownApiFactory.AdminPassword
        });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.True(HasAuthCookie(login), "Ожидали Set-Cookie Crown.Auth после логина.");

        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var user = await me.Content.ReadFromJsonAsync<CurrentUserResponse>();
        Assert.NotNull(user);
        Assert.Equal(CrownApiFactory.AdminUserName, user.UserName);
        Assert.Contains(AppRoles.Administrator, user.Roles);
    }

    [Fact]
    public async Task Admin_CanCallProtectedDepartmentPermissions()
    {
        using var client = CreateCookieClient();
        await LoginAsync(client, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var response = await client.GetAsync("/api/department-permissions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Department_CannotCallAdminOnlyApi()
    {
        using var client = CreateCookieClient();
        await LoginAsync(client, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);

        var me = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var forbidden = await client.GetAsync("/api/department-permissions");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var users = await client.GetAsync("/api/users");
        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
    }

    private HttpClient CreateCookieClient() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static async Task LoginAsync(HttpClient client, string userName, string password)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new { userName, password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    private static bool HasAuthCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return false;
        }

        return cookies.Any(c => c.StartsWith("Crown.Auth", StringComparison.Ordinal));
    }
}
