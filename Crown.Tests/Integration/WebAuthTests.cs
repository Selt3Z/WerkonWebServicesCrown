using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

public sealed class WebAuthTests : IClassFixture<CrownWebAppFixture>
{
    private readonly CrownWebAppFixture _app;

    public WebAuthTests(CrownWebAppFixture app) => _app = app;

    [Theory]
    [InlineData("/")]
    [InlineData("/settings")]
    [InlineData("/users")]
    [InlineData("/settings/department-permissions")]
    [InlineData("/requests/new")]
    public async Task ProtectedPage_Anonymous_RedirectsToLogin(string url)
    {
        using var client = CreateClient();
        var response = await client.GetAsync(url);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location?.OriginalString ?? string.Empty;
        Assert.StartsWith("/login", location, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoginGet_RendersForm()
    {
        using var client = CreateClient();
        var response = await client.GetAsync("/login");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("name=\"UserName\"", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Password\"", html, StringComparison.Ordinal);
        Assert.Contains("__RequestVerificationToken", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginPost_AsAdmin_RedirectsAndSetsCookie()
    {
        using var client = CreateClient();
        var login = await PostLoginAsync(client, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/", login.Headers.Location?.OriginalString);
        Assert.True(HasAuthCookie(login), "Web должен пробросить Set-Cookie Crown.Auth с API.");
    }

    [Fact]
    public async Task Admin_CanOpenRequestsAndSettings()
    {
        using var client = CreateClient();
        await PostLoginAsync(client, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        var homeHtml = await home.Content.ReadAsStringAsync();
        Assert.Contains("Заявки", homeHtml, StringComparison.Ordinal);

        var settings = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        var settingsHtml = await settings.Content.ReadAsStringAsync();
        Assert.Contains("Настройки", settingsHtml, StringComparison.Ordinal);
        Assert.Contains("Часовой пояс", settingsHtml, StringComparison.Ordinal);
        Assert.Contains("__RequestVerificationToken", settingsHtml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Department_CanOpenRequests_AndNewRequestForm()
    {
        using var client = CreateClient();
        await PostLoginAsync(client, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);

        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Contains("Заявки", await home.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var form = await client.GetAsync("/requests/new");
        Assert.Equal(HttpStatusCode.OK, form.StatusCode);
        var formHtml = await form.Content.ReadAsStringAsync();
        Assert.Contains("Подать заявку", formHtml, StringComparison.Ordinal);
        Assert.Contains("__RequestVerificationToken", formHtml, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/settings")]
    [InlineData("/users")]
    [InlineData("/settings/department-permissions")]
    public async Task Department_AdminPage_RedirectsToAccessDenied(string url)
    {
        using var client = CreateClient();
        await PostLoginAsync(client, CrownApiFactory.DepartmentUserName, CrownApiFactory.DepartmentPassword);

        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/access-denied", response.Headers.Location?.OriginalString);

        var denied = await client.GetAsync("/access-denied");
        Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
        Assert.Contains("Нет доступа", await denied.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoginPost_WithWrongPassword_ShowsError()
    {
        using var client = CreateClient();
        var response = await PostLoginAsync(client, CrownApiFactory.AdminUserName, "WrongPassword123!");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("login-alert-block", html, StringComparison.Ordinal);
        Assert.False(HasAuthCookie(response));
    }

    private HttpClient CreateClient() =>
        _app.Web.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string userName, string password)
    {
        var loginPage = await client.GetAsync("/login");
        loginPage.EnsureSuccessStatusCode();
        var html = await loginPage.Content.ReadAsStringAsync();
        var token = ExtractAntiforgeryToken(html);

        return await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = userName,
            ["Password"] = password,
            ["__RequestVerificationToken"] = token
        }));
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = Regex.Match(
            html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            match = Regex.Match(
                html,
                "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"",
                RegexOptions.CultureInvariant);
        }

        Assert.True(match.Success, "На форме логина нет antiforgery-токена.");
        return match.Groups[1].Value;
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
