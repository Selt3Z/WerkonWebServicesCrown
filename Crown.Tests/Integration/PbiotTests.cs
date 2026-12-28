using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Crown.Contracts.Pbiot;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

internal static class PbiotTestData
{
    public static PbiotStartRequest Candidate() => new()
    {
        FullName = "Иванов Иван",
        BirthDate = new DateOnly(1990, 5, 17),
        Position = "Оператор ПРС"
    };
}

public sealed class PbiotApiTests : IClassFixture<CrownApiFactory>
{
    private readonly CrownApiFactory _factory;

    public PbiotApiTests(CrownApiFactory factory) => _factory = factory;

    [Fact]
    public async Task TestAccount_IsHiddenFromUserList()
    {
        using var client = CreateCookieClient();
        await LoginAsync(client, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var response = await client.GetAsync("/api/users?take=200");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"userName\":\"test\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Candidate_CannotReadBusinessApi()
    {
        using var client = CreateCookieClient();
        await LoginAsync(client, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);

        var requests = await client.GetAsync("/api/requests");
        Assert.Equal(HttpStatusCode.Forbidden, requests.StatusCode);

        var settings = await client.GetAsync("/api/settings");
        Assert.Equal(HttpStatusCode.Forbidden, settings.StatusCode);
    }

    [Fact]
    public async Task Candidate_CanPassQuiz_AndScoreIsCounted()
    {
        using var client = CreateCookieClient();
        await LoginAsync(client, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);

        var start = await client.PostAsJsonAsync("/api/pbiot/start", PbiotTestData.Candidate());
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);

        var attemptId = (await start.Content.ReadFromJsonAsync<PbiotStartResponse>())!.AttemptId;

        var quizResponse = await client.GetAsync($"/api/pbiot/quiz?attemptId={attemptId}");
        Assert.Equal(HttpStatusCode.OK, quizResponse.StatusCode);
        var quiz = await quizResponse.Content.ReadFromJsonAsync<PbiotQuizResponse>();
        Assert.NotNull(quiz);
        Assert.Equal(11, quiz.Questions.Count);
        Assert.DoesNotContain("correctOptionId", await quizResponse.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);

        var answers = quiz.Questions.ToDictionary(q => q.Id, q => q.IsText ? "Ответ" : q.Options[0].Id);
        var submit = await client.PostAsJsonAsync("/api/pbiot/submit", new PbiotSubmitRequest { AttemptId = attemptId, Answers = answers });
        Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        var result = await submit.Content.ReadFromJsonAsync<PbiotResultResponse>();
        Assert.NotNull(result);
        Assert.Equal(10, result.QuestionCount);
        Assert.InRange(result.CorrectCount, 0, 10);
        Assert.Equal(10 - result.CorrectCount <= 5, result.Passed);
        Assert.Equal("Иванов Иван", result.FullName);
        Assert.Equal("Ответ", Assert.Single(result.TextAnswers).Answer);

        Assert.True(File.Exists(_factory.PbiotLastAttemptPath));
        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(_factory.PbiotLastAttemptPath));
        Assert.Equal(result.CorrectCount, doc.RootElement.GetProperty("correctCount").GetInt32());
        Assert.Equal(10, doc.RootElement.GetProperty("questionCount").GetInt32());
    }

    [Fact]
    public async Task Journal_RequiresPassword_AndReturnsAllAttempts()
    {
        using var factory = new CrownApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        await LoginAsync(client, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);

        for (var i = 0; i < 2; i++)
        {
            var quiz = await StartQuizAsync(client);
            var answers = quiz.Questions.ToDictionary(q => q.Id, q => q.IsText ? "Ответ" : q.Options[0].Id);
            var submit = await client.PostAsJsonAsync(
                "/api/pbiot/submit",
                new PbiotSubmitRequest { AttemptId = quiz.AttemptId, Answers = answers });
            Assert.Equal(HttpStatusCode.OK, submit.StatusCode);
        }

        var denied = await client.PostAsJsonAsync("/api/pbiot/journal", new PbiotJournalRequest { Password = "wrong" });
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);

        var response = await client.PostAsJsonAsync(
            "/api/pbiot/journal",
            new PbiotJournalRequest { Password = CrownApiFactory.PbiotPassword });
        var journal = await response.Content.ReadFromJsonAsync<PbiotJournalResponse>();
        Assert.NotNull(journal);
        Assert.Equal(2, journal.Items.Count);

        using var workbook = new ClosedXML.Excel.XLWorkbook(new MemoryStream(Convert.FromBase64String(journal.ExcelBase64)));
        var sheet = workbook.Worksheets.First();
        Assert.Equal(3, sheet.LastRowUsed()!.RowNumber());
        Assert.Equal("Иванов Иван", sheet.Cell(2, 3).GetString());
    }

    [Fact]
    public async Task Admin_CanSetDuration_AndItAppliesToNewAttempt()
    {
        using var factory = new CrownApiFactory();
        var options = new WebApplicationFactoryClientOptions { HandleCookies = true };
        using var admin = factory.CreateClient(options);
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var bad = await admin.PutAsJsonAsync(
            "/api/settings/pbiot/duration",
            new UpdatePbiotDurationRequest { DurationMinutes = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var ok = await admin.PutAsJsonAsync(
            "/api/settings/pbiot/duration",
            new UpdatePbiotDurationRequest { DurationMinutes = 45 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        using var candidate = factory.CreateClient(options);
        await LoginAsync(candidate, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        var info = await candidate.GetFromJsonAsync<PbiotExamInfoResponse>("/api/pbiot/info");
        Assert.Equal(45, info!.DurationMinutes);

        var quiz = await StartQuizAsync(candidate);
        Assert.InRange(quiz.RemainingSeconds, 44 * 60, 45 * 60);
    }

    [Fact]
    public async Task Cancel_IsJournaled_AndEntryIsDeletedOnlyWithPassword()
    {
        using var factory = new CrownApiFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        await LoginAsync(client, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        var quiz = await StartQuizAsync(client);

        var cancelled = await client.PostAsJsonAsync(
            "/api/pbiot/cancel",
            new PbiotCancelRequest { AttemptId = quiz.AttemptId });
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.GetAsync($"/api/pbiot/quiz?attemptId={quiz.AttemptId}")).StatusCode);

        var entry = Assert.Single(await ReadJournalAsync(client));
        Assert.True(entry.Cancelled);
        Assert.Equal("Иванов Иван", entry.FullName);

        var denied = await client.PostAsJsonAsync(
            "/api/pbiot/journal/delete",
            new PbiotJournalDeleteRequest { Id = entry.Id, Password = "wrong" });
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        Assert.Single(await ReadJournalAsync(client));

        var deleted = await client.PostAsJsonAsync(
            "/api/pbiot/journal/delete",
            new PbiotJournalDeleteRequest { Id = entry.Id, Password = CrownApiFactory.PbiotPassword });
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await ReadJournalAsync(client));
    }

    private static async Task<List<PbiotResultResponse>> ReadJournalAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/pbiot/journal",
            new PbiotJournalRequest { Password = CrownApiFactory.PbiotPassword });
        return (await response.Content.ReadFromJsonAsync<PbiotJournalResponse>())!.Items;
    }

    [Fact]
    public async Task Admin_CanSetMaxErrors()
    {
        using var factory = new CrownApiFactory();
        var options = new WebApplicationFactoryClientOptions { HandleCookies = true };
        using var admin = factory.CreateClient(options);
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var bad = await admin.PutAsJsonAsync(
            "/api/settings/pbiot/max-errors",
            new UpdatePbiotMaxErrorsRequest { MaxErrors = 101 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var ok = await admin.PutAsJsonAsync(
            "/api/settings/pbiot/max-errors",
            new UpdatePbiotMaxErrorsRequest { MaxErrors = 2 });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        using var candidate = factory.CreateClient(options);
        await LoginAsync(candidate, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        var info = await candidate.GetFromJsonAsync<PbiotExamInfoResponse>("/api/pbiot/info");
        Assert.Equal(2, info!.MaxErrors);
    }

    private static async Task<PbiotQuizResponse> StartQuizAsync(HttpClient client)
    {
        var start = await client.PostAsJsonAsync("/api/pbiot/start", PbiotTestData.Candidate());
        var attemptId = (await start.Content.ReadFromJsonAsync<PbiotStartResponse>())!.AttemptId;
        return (await client.GetFromJsonAsync<PbiotQuizResponse>($"/api/pbiot/quiz?attemptId={attemptId}"))!;
    }

    [Fact]
    public async Task Admin_CanSetPbiotPassword_AndCandidateCanLogin()
    {
        using var admin = CreateCookieClient();
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var get = await admin.GetAsync("/api/settings/pbiot");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        var settings = await get.Content.ReadFromJsonAsync<PbiotSettingsResponse>();
        Assert.NotNull(settings);
        Assert.Equal("test", settings.UserName);
        Assert.True(settings.PasswordSet);

        var put = await admin.PutAsJsonAsync("/api/settings/pbiot/password", new UpdatePbiotPasswordRequest
        {
            Password = "Test456!",
            ConfirmPassword = "Test456!"
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        using var candidate = CreateCookieClient();
        var login = await candidate.PostAsJsonAsync("/api/auth/login", new
        {
            userName = CrownApiFactory.PbiotUserName,
            password = "Test456!"
        });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        // Вернуть пароль фикстуры, чтобы соседние тесты класса не отвалились.
        var restore = await admin.PutAsJsonAsync("/api/settings/pbiot/password", new UpdatePbiotPasswordRequest
        {
            Password = CrownApiFactory.PbiotPassword,
            ConfirmPassword = CrownApiFactory.PbiotPassword
        });
        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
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
}

public sealed class PbiotWebTests : IClassFixture<CrownWebAppFixture>
{
    private readonly CrownWebAppFixture _app;

    public PbiotWebTests(CrownWebAppFixture app) => _app = app;

    [Fact]
    public async Task TestLogin_RedirectsToPbiot_WithoutSidebar()
    {
        using var client = CreateClient();
        var login = await PostLoginAsync(client, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/pbiot", login.Headers.Location?.OriginalString);

        var start = await client.GetAsync("/pbiot");
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var html = await start.Content.ReadAsStringAsync();
        Assert.Contains("Начать тестирование", html, StringComparison.Ordinal);
        Assert.DoesNotContain("nav-sidebar", html, StringComparison.Ordinal);

        var home = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.Redirect, home.StatusCode);
        Assert.Equal("/pbiot", home.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Admin_SeesPbiotSettingsButton()
    {
        using var client = CreateClient();
        await PostLoginAsync(client, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var settings = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.OK, settings.StatusCode);
        var html = await settings.Content.ReadAsStringAsync();
        Assert.Contains("/settings/pbiot", html, StringComparison.Ordinal);
        Assert.Contains("Тестирование ПБиОТ", html, StringComparison.Ordinal);

        var page = await client.GetAsync("/settings/pbiot");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var pageHtml = await page.Content.ReadAsStringAsync();
        Assert.Contains("value=\"test\"", pageHtml, StringComparison.Ordinal);
        Assert.Contains("Импорт вопросов", pageHtml, StringComparison.Ordinal);
        Assert.Contains("id=\"pbiot-import-file\"", pageHtml, StringComparison.Ordinal);
        Assert.Contains("pbiot-map-question", pageHtml, StringComparison.Ordinal);
        Assert.Contains("pbiot-map-correct", pageHtml, StringComparison.Ordinal);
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
        return await client.PostAsync("/login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["UserName"] = userName,
            ["Password"] = password,
            ["__RequestVerificationToken"] = match.Groups[1].Value
        }));
    }
}
