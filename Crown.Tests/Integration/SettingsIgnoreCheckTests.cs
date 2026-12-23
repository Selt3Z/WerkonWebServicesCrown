using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crown.Contracts.Settings;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

public sealed class SettingsIgnoreCheckApiTests
{
    [Fact]
    public async Task GetSettings_DefaultsIgnoreCheckTo120Minutes()
    {
        using var factory = new CrownApiFactory();
        using var client = CreateCookieClient(factory);
        await LoginAsync(client);

        var response = await client.GetAsync("/api/settings");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var settings = await response.Content.ReadFromJsonAsync<SettingsResponse>();
        Assert.NotNull(settings);
        Assert.Equal(120, settings.RequestIgnoreCheckMinutes);
        Assert.Equal(5, settings.RequestIgnoreCheckIntervalMinutes);
    }

    [Fact]
    public async Task PutSettings_PersistsIgnoreCheckMinutes()
    {
        using var factory = new CrownApiFactory();
        using var client = CreateCookieClient(factory);
        await LoginAsync(client);

        var put = await client.PutAsJsonAsync("/api/settings", new UpdateSettingsRequest
        {
            RequestIgnoreCheckMinutes = 45,
            RequestIgnoreCheckIntervalMinutes = 10
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<SettingsResponse>();
        Assert.NotNull(saved);
        Assert.Equal(45, saved.RequestIgnoreCheckMinutes);
        Assert.Equal(10, saved.RequestIgnoreCheckIntervalMinutes);

        var get = await client.GetFromJsonAsync<SettingsResponse>("/api/settings");
        Assert.NotNull(get);
        Assert.Equal(45, get.RequestIgnoreCheckMinutes);
        Assert.Equal(10, get.RequestIgnoreCheckIntervalMinutes);
    }

    [Fact]
    public async Task PutSettings_ZeroDisablesIgnoreCheck()
    {
        using var factory = new CrownApiFactory();
        using var client = CreateCookieClient(factory);
        await LoginAsync(client);

        var put = await client.PutAsJsonAsync("/api/settings", new UpdateSettingsRequest
        {
            RequestIgnoreCheckMinutes = 0
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        var saved = await put.Content.ReadFromJsonAsync<SettingsResponse>();
        Assert.NotNull(saved);
        Assert.Equal(0, saved.RequestIgnoreCheckMinutes);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10081)]
    public async Task PutSettings_RejectsIgnoreCheckOutOfRange(int minutes)
    {
        using var factory = new CrownApiFactory();
        using var client = CreateCookieClient(factory);
        await LoginAsync(client);

        var put = await client.PutAsJsonAsync("/api/settings", new UpdateSettingsRequest
        {
            RequestIgnoreCheckMinutes = minutes
        });
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        var json = await put.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("invalid_ignore_check_minutes", doc.RootElement.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(61)]
    public async Task PutSettings_RejectsIgnoreCheckIntervalOutOfRange(int minutes)
    {
        using var factory = new CrownApiFactory();
        using var client = CreateCookieClient(factory);
        await LoginAsync(client);

        var put = await client.PutAsJsonAsync("/api/settings", new UpdateSettingsRequest
        {
            RequestIgnoreCheckIntervalMinutes = minutes
        });
        Assert.Equal(HttpStatusCode.BadRequest, put.StatusCode);
        var json = await put.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("invalid_ignore_check_interval_minutes", doc.RootElement.GetProperty("code").GetString());
    }

    private static HttpClient CreateCookieClient(CrownApiFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

    private static async Task LoginAsync(HttpClient client)
    {
        var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            userName = CrownApiFactory.AdminUserName,
            password = CrownApiFactory.AdminPassword
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }
}

public sealed class SettingsIgnoreCheckWebTests : IClassFixture<CrownWebAppFixture>
{
    private readonly CrownWebAppFixture _app;

    public SettingsIgnoreCheckWebTests(CrownWebAppFixture app) => _app = app;

    [Fact]
    public async Task SettingsPage_ShowsIgnoreCheckInMinutes()
    {
        using var client = _app.Web.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginPage = await client.GetAsync("/login");
        loginPage.EnsureSuccessStatusCode();
        var loginHtml = await loginPage.Content.ReadAsStringAsync();
        var token = ExtractAntiforgeryToken(loginHtml);
        var login = await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = CrownApiFactory.AdminUserName,
            ["Password"] = CrownApiFactory.AdminPassword,
            ["__RequestVerificationToken"] = token
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var settings = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        var html = await settings.Content.ReadAsStringAsync();
        Assert.Contains("Проверка заявки без внимания, минут", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Проверка заявки без внимания, часов", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Input.RequestIgnoreCheckMinutes\"", html, StringComparison.Ordinal);
        Assert.Contains("max=\"10080\"", html, StringComparison.Ordinal);
        Assert.Contains("0 — не проверять", html, StringComparison.Ordinal);
        Assert.Contains("Интервал проверки, минут", html, StringComparison.Ordinal);
        Assert.Contains("name=\"Input.RequestIgnoreCheckIntervalMinutes\"", html, StringComparison.Ordinal);
        Assert.Contains("max=\"60\"", html, StringComparison.Ordinal);
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(
            html,
            "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        if (!match.Success)
        {
            match = System.Text.RegularExpressions.Regex.Match(
                html,
                "value=\"([^\"]+)\"[^>]*name=\"__RequestVerificationToken\"",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        }

        Assert.True(match.Success, "На форме логина нет antiforgery-токена.");
        return match.Groups[1].Value;
    }
}
