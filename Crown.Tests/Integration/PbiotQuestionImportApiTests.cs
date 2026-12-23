using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ClosedXML.Excel;
using Crown.Contracts.Import;
using Crown.Contracts.Pbiot;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Crown.Tests.Integration;

public sealed class PbiotQuestionImportApiTests
{
    [Fact]
    public async Task Admin_CanPreviewAnalyzeAndCommitQuestions()
    {
        using var factory = new CrownApiFactory();
        using var admin = CreateCookieClient(factory);
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var settings = await admin.GetFromJsonAsync<PbiotSettingsResponse>("/api/settings/pbiot");
        Assert.NotNull(settings);
        Assert.Equal(11, settings.QuestionCount);

        var bytes = BuildWorkbook();
        using var previewContent = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        previewContent.Add(file, "file", "questions.xlsx");
        var preview = await admin.PostAsync("/api/settings/pbiot/questions/preview", previewContent);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewBody = await preview.Content.ReadFromJsonAsync<SpreadsheetImportPreviewResponse>();
        Assert.NotNull(previewBody);
        Assert.Equal(5, previewBody.Headers.Count);

        var mapping = new PbiotQuestionImportRequest
        {
            FileBase64 = Convert.ToBase64String(bytes),
            QuestionColumn = 0,
            OptionColumns = [1, 2, 3],
            CorrectColumn = 4
        };

        var analyze = await admin.PostAsJsonAsync("/api/settings/pbiot/questions/analyze", mapping);
        Assert.Equal(HttpStatusCode.OK, analyze.StatusCode);
        var analyzed = await analyze.Content.ReadFromJsonAsync<SpreadsheetImportAnalyzeResponse>();
        Assert.NotNull(analyzed);
        Assert.Equal(2, analyzed.OkRows);
        Assert.Equal(0, analyzed.Errors);

        var commit = await admin.PostAsJsonAsync("/api/settings/pbiot/questions/commit", mapping);
        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        var saved = await commit.Content.ReadFromJsonAsync<PbiotQuestionImportCommitResponse>();
        Assert.NotNull(saved);
        Assert.Equal(2, saved.QuestionCount);
        Assert.True(File.Exists(factory.PbiotQuestionsPath));

        using var candidate = CreateCookieClient(factory);
        await LoginAsync(candidate, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        var start = await candidate.PostAsJsonAsync("/api/pbiot/start", PbiotTestData.Candidate());
        Assert.Equal(HttpStatusCode.OK, start.StatusCode);
        var quizUrl = $"/api/pbiot/quiz?attemptId={(await start.Content.ReadFromJsonAsync<PbiotStartResponse>())!.AttemptId}";
        var quiz = await candidate.GetFromJsonAsync<PbiotQuizResponse>(quizUrl);
        Assert.NotNull(quiz);
        Assert.Equal(2, quiz.Questions.Count);
        Assert.Equal("Импортированный вопрос 1?", quiz.Questions[0].Text);
        Assert.DoesNotContain("correctOptionId", await (await candidate.GetAsync(quizUrl)).Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Commit_RejectsBadRows_AndCandidateIsForbidden()
    {
        using var factory = new CrownApiFactory();
        using var admin = CreateCookieClient(factory);
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var bytes = BuildWorkbook(correct: "Z");
        var mapping = new PbiotQuestionImportRequest
        {
            FileBase64 = Convert.ToBase64String(bytes),
            QuestionColumn = 0,
            OptionColumns = [1, 2, 3],
            CorrectColumn = 4
        };

        var commit = await admin.PostAsJsonAsync("/api/settings/pbiot/questions/commit", mapping);
        Assert.Equal(HttpStatusCode.BadRequest, commit.StatusCode);
        using var doc = JsonDocument.Parse(await commit.Content.ReadAsStringAsync());
        Assert.Equal("pbiot_import_has_errors", doc.RootElement.GetProperty("code").GetString());
        Assert.False(File.Exists(factory.PbiotQuestionsPath));

        using var candidate = CreateCookieClient(factory);
        await LoginAsync(candidate, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        var forbidden = await candidate.PostAsJsonAsync("/api/settings/pbiot/questions/analyze", mapping);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Commit_BlockedWhileAttemptInProgress()
    {
        using var factory = new CrownApiFactory();
        using var candidate = CreateCookieClient(factory);
        await LoginAsync(candidate, CrownApiFactory.PbiotUserName, CrownApiFactory.PbiotPassword);
        Assert.Equal(HttpStatusCode.OK, (await candidate.PostAsJsonAsync("/api/pbiot/start", PbiotTestData.Candidate())).StatusCode);

        using var admin = CreateCookieClient(factory);
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);
        var bytes = BuildWorkbook();
        var commit = await admin.PostAsJsonAsync("/api/settings/pbiot/questions/commit", new PbiotQuestionImportRequest
        {
            FileBase64 = Convert.ToBase64String(bytes),
            QuestionColumn = 0,
            OptionColumns = [1, 2, 3],
            CorrectColumn = 4
        });
        Assert.Equal(HttpStatusCode.BadRequest, commit.StatusCode);
        using var doc = JsonDocument.Parse(await commit.Content.ReadAsStringAsync());
        Assert.Equal("pbiot_attempt_in_progress", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Admin_CanCommitJsonBank()
    {
        using var factory = new CrownApiFactory();
        using var admin = CreateCookieClient(factory);
        await LoginAsync(admin, CrownApiFactory.AdminUserName, CrownApiFactory.AdminPassword);

        var json = System.Text.Encoding.UTF8.GetBytes(
            """[{"question":"Из JSON?","options":["Да","Нет"],"correct":"A"}]""");
        var commit = await admin.PostAsJsonAsync("/api/settings/pbiot/questions/commit", new PbiotQuestionImportRequest
        {
            FileBase64 = Convert.ToBase64String(json),
            IsJson = true
        });

        Assert.Equal(HttpStatusCode.OK, commit.StatusCode);
        var settings = await admin.GetFromJsonAsync<PbiotSettingsResponse>("/api/settings/pbiot");
        Assert.NotNull(settings);
        Assert.Equal(1, settings.QuestionCount);
    }

    private static byte[] BuildWorkbook(string correct = "B")
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("q");
        sheet.Cell(1, 1).Value = "Вопрос";
        sheet.Cell(1, 2).Value = "A";
        sheet.Cell(1, 3).Value = "B";
        sheet.Cell(1, 4).Value = "C";
        sheet.Cell(1, 5).Value = "Правильный";
        sheet.Cell(2, 1).Value = "Импортированный вопрос 1?";
        sheet.Cell(2, 2).Value = "Нет";
        sheet.Cell(2, 3).Value = "Да";
        sheet.Cell(2, 4).Value = "Не знаю";
        sheet.Cell(2, 5).Value = correct;
        sheet.Cell(3, 1).Value = "Импортированный вопрос 2?";
        sheet.Cell(3, 2).Value = "Раз";
        sheet.Cell(3, 3).Value = "Два";
        sheet.Cell(3, 4).Value = "Три";
        sheet.Cell(3, 5).Value = "1";

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private static HttpClient CreateCookieClient(CrownApiFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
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
