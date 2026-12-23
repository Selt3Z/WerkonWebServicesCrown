using ClosedXML.Excel;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Pbiot;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Crown.Tests;

public sealed class PbiotQuestionImportTests
{
    [Theory]
    [InlineData("B", "b")]
    [InlineData("b)", "b")]
    [InlineData("Б", "b")]
    [InlineData("В", "c")]
    [InlineData("2", "b")]
    [InlineData("вариант 2", "b")]
    [InlineData("Второй", "b")]
    public void TryResolveCorrect_AcceptsLetterNumberAndText(string raw, string expected)
    {
        var columns = new[] { "Первый", "Второй", "Третий" };
        var options = new[]
        {
            new PbiotQuestionBank.Option { Id = "a", Text = "Первый" },
            new PbiotQuestionBank.Option { Id = "b", Text = "Второй" },
            new PbiotQuestionBank.Option { Id = "c", Text = "Третий" }
        };

        Assert.True(PbiotQuestionImportService.TryResolveCorrect(raw, columns, options, out var id));
        Assert.Equal(expected, id);
    }

    [Fact]
    public void TryResolveCorrect_RejectsUnknown()
    {
        var columns = new[] { "Да", "Нет" };
        var options = new[]
        {
            new PbiotQuestionBank.Option { Id = "a", Text = "Да" },
            new PbiotQuestionBank.Option { Id = "b", Text = "Нет" }
        };

        Assert.False(PbiotQuestionImportService.TryResolveCorrect("C", columns, options, out _));
        Assert.False(PbiotQuestionImportService.TryResolveCorrect("", columns, options, out _));
    }

    [Fact]
    public void Analyze_ReadsMappedColumns_AndFlagsBadCorrect()
    {
        var quiz = CreateQuiz();
        var import = new PbiotQuestionImportService(quiz);
        var bytes = BuildWorkbook(
            ["Код", "Текст", "A", "B", "Верный"],
            ["q1", "Вопрос один?", "Да", "Нет", "A"],
            ["q2", "Вопрос два?", "Да", "Нет", "Z"]);

        var analyze = import.Analyze(new PbiotQuestionImportRequest
        {
            FileBase64 = Convert.ToBase64String(bytes),
            IdColumn = 0,
            QuestionColumn = 1,
            OptionColumns = [2, 3],
            CorrectColumn = 4
        });

        Assert.Equal(2, analyze.TotalRows);
        Assert.Equal(1, analyze.OkRows);
        Assert.Equal(1, analyze.Errors);
        Assert.Equal("correct_unknown", analyze.SampleErrors[0].Code);
    }

    [Fact]
    public void Commit_ReplacesBank()
    {
        var quiz = CreateQuiz();
        var import = new PbiotQuestionImportService(quiz);
        var bytes = BuildWorkbook(
            ["Вопрос", "Вариант 1", "Вариант 2", "Правильный"],
            ["Новый вопрос?", "Да", "Нет", "2"]);

        var saved = import.Commit(new PbiotQuestionImportRequest
        {
            FileBase64 = Convert.ToBase64String(bytes),
            QuestionColumn = 0,
            OptionColumns = [1, 2],
            CorrectColumn = 3
        });

        Assert.Equal(1, saved.QuestionCount);
        Assert.Equal(1, quiz.GetQuestionCount());
        var start = quiz.Start(Integration.PbiotTestData.Candidate());
        Assert.Equal(1, start.QuestionCount);
        var question = quiz.GetQuiz(start.AttemptId).Questions.Single();
        Assert.Equal("Новый вопрос?", question.Text);
        Assert.Equal(2, question.Options.Count);
    }

    private static PbiotQuizService CreateQuiz()
    {
        var dir = Path.Combine(Path.GetTempPath(), "crown-pbiot-unit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var bundled = Path.Combine(dir, "bundled.json");
        File.WriteAllText(bundled, """
            {"title":"Тест","questions":[{"id":"q1","text":"Старый?","options":[{"id":"a","text":"Да"},{"id":"b","text":"Нет"}],"correctOptionId":"a"}]}
            """);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Pbiot:QuestionsPath"] = Path.Combine(dir, "imported.json"),
                ["Pbiot:LastAttemptPath"] = Path.Combine(dir, "last-attempt.json")
            })
            .Build();

        var env = new FakeEnv { ContentRootPath = dir };
        var attachments = Microsoft.Extensions.Options.Options.Create(
            new Crown.Infrastructure.Attachments.AttachmentStorageOptions { RootPath = dir });
        return new PbiotQuizService(
            config,
            env,
            attachments,
            new Crown.Infrastructure.Time.AppTimeZone(
                config,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<Crown.Infrastructure.Time.AppTimeZone>.Instance),
            new PbiotJournal(
                config,
                attachments,
                new Crown.Infrastructure.Time.AppTimeZone(
                    config,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<Crown.Infrastructure.Time.AppTimeZone>.Instance)));
    }

    private static byte[] BuildWorkbook(string[] headers, params string[][] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("q");
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
        }

        for (var r = 0; r < rows.Length; r++)
        {
            for (var c = 0; c < rows[r].Length; c++)
            {
                sheet.Cell(r + 2, c + 1).Value = rows[r][c];
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private sealed class FakeEnv : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Crown.Tests";
        public string ContentRootPath { get; set; } = ".";
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
