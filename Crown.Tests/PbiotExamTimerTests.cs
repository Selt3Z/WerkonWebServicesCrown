using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Pbiot;
using Crown.Infrastructure.Time;
using Crown.Tests.Integration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Crown.Tests;

public sealed class PbiotExamTimerTests
{
    [Fact]
    public void BeforeDeadline_AllAnswersRequired()
    {
        var (quiz, clock) = Create(questions: 6);
        var id = Start(quiz);
        clock.Now = clock.Now.AddMinutes(19);

        Assert.Throws<PbiotQuizException>(() => quiz.Submit(id, Answers(1)));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void AtDeadline_PartialAnswersAccepted_FiveErrorsAllowed(int answered, bool passed)
    {
        var (quiz, clock) = Create(questions: 6);
        var id = Start(quiz);
        clock.Now = clock.Now.AddMinutes(20);

        var result = quiz.Submit(id, Answers(answered));

        Assert.Equal(answered, result.CorrectCount);
        Assert.Equal(passed, result.Passed);
    }

    [Fact]
    public void LongAfterDeadline_AnswersIgnored_AndImportNotBlocked()
    {
        var (quiz, clock) = Create(questions: 6);
        var id = Start(quiz);
        clock.Now = clock.Now.AddMinutes(30);

        Assert.False(quiz.HasActiveAttempt());
        Assert.Equal(0, quiz.Submit(id, Answers(6)).CorrectCount);
    }

    [Fact]
    public void RepeatedStart_KeepsTimer_OnlyForSameCandidate()
    {
        var (quiz, clock) = Create(questions: 1);
        var first = quiz.Start(PbiotTestData.Candidate());
        clock.Now = clock.Now.AddMinutes(5);

        Assert.Equal(first.AttemptId, Start(quiz));
        Assert.Equal(15 * 60, quiz.GetQuiz(first.AttemptId).RemainingSeconds);
        Assert.NotEqual(first.AttemptId, Start(quiz, "Петров Пётр"));
    }

    [Fact]
    public void ConcurrentAttempts_DoNotAffectEachOther()
    {
        var (quiz, _) = Create(questions: 1);
        var first = Start(quiz);
        var second = Start(quiz, "Петров Пётр");
        var third = Start(quiz, "Сидоров Сидор");

        quiz.Cancel(third);
        var secondResult = quiz.Submit(second, Answers(1));

        Assert.Equal("Петров Пётр", secondResult.FullName);
        Assert.Equal("Иванов Иван", quiz.GetActiveCandidateName(first));
        Assert.Null(quiz.GetResult(first));
        Assert.Equal("Иванов Иван", quiz.Submit(first, Answers(1)).FullName);
        Assert.Equal("Петров Пётр", quiz.GetResult(second)?.FullName);
        Assert.Throws<PbiotQuizException>(() => quiz.GetQuiz(third));
    }

    [Fact]
    public void MaxErrors_IsFixedAtStart()
    {
        var (quiz, clock) = Create(questions: 2);
        var strict = quiz.Start(PbiotTestData.Candidate(), maxErrors: 0).AttemptId;
        clock.Now = clock.Now.AddMinutes(20);

        var result = quiz.Submit(strict, Answers(1));

        Assert.False(result.Passed);
        Assert.Equal(0, result.MaxErrors);
    }

    [Fact]
    public void Start_RejectsUnknownPosition()
    {
        var (quiz, _) = Create(questions: 1);
        var request = PbiotTestData.Candidate();
        request.Position = "Директор";

        Assert.Throws<PbiotQuizException>(() => quiz.Start(request));
    }

    [Fact]
    public void TextAnswer_IsReturnedForProctor_AndNotScored()
    {
        var (quiz, _) = Create(questions: 2, textQuestion: true);
        var id = Start(quiz);
        var answers = Answers(2);
        answers["t1"] = "  Остановить работы  ";

        var result = quiz.Submit(id, answers);

        Assert.Equal(2, result.CorrectCount);
        Assert.Equal(2, result.QuestionCount);
        var text = Assert.Single(result.TextAnswers);
        Assert.Equal(3, text.Number);
        Assert.Equal("Остановить работы", text.Answer);
    }

    [Theory]
    [InlineData("a,b", 1)]
    [InlineData("b,a", 1)]
    [InlineData("a", 0)]
    [InlineData("a,b,c", 0)]
    public void MultipleChoice_ScoresOnlyExactSet(string chosen, int correct)
    {
        var (quiz, _) = Create(questions: 0, multiple: true);
        var id = Start(quiz);

        var result = quiz.Submit(id, new Dictionary<string, string> { ["m1"] = chosen });

        Assert.Equal(correct, result.CorrectCount);
    }

    private static Guid Start(PbiotQuizService quiz, string fullName = "Иванов Иван")
    {
        var request = PbiotTestData.Candidate();
        request.FullName = fullName;
        return quiz.Start(request).AttemptId;
    }

    private static Dictionary<string, string> Answers(int count) =>
        Enumerable.Range(1, count).ToDictionary(i => $"q{i}", _ => "a");

    private static (PbiotQuizService Quiz, Clock Clock) Create(int questions, bool textQuestion = false, bool multiple = false)
    {
        var dir = Path.Combine(Path.GetTempPath(), "crown-pbiot-timer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var items = Enumerable.Range(1, questions).Select(i =>
            $$"""{"id":"q{{i}}","text":"?","options":[{"id":"a","text":"Да"},{"id":"b","text":"Нет"}],"correctOptionId":"a"}""");
        if (textQuestion)
        {
            items = items.Append("""{"id":"t1","type":"text","text":"Опишите."}""");
        }

        if (multiple)
        {
            items = items.Append("""{"id":"m1","text":"?","options":[{"id":"a","text":"1"},{"id":"b","text":"2"},{"id":"c","text":"3"}],"correctOptionIds":["a","b"]}""");
        }

        var bank = Path.Combine(dir, "bank.json");
        File.WriteAllText(bank, $$"""{"title":"Тест","questions":[{{string.Join(',', items)}}]}""");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Pbiot:QuestionsPath"] = bank,
                ["Pbiot:LastAttemptPath"] = Path.Combine(dir, "last-attempt.json")
            })
            .Build();
        var clock = new Clock();
        var quiz = new PbiotQuizService(
            config,
            new Env { ContentRootPath = dir },
            Options.Create(new AttachmentStorageOptions { RootPath = dir }),
            new AppTimeZone(config, NullLogger<AppTimeZone>.Instance),
            new PbiotJournal(
                config,
                Options.Create(new AttachmentStorageOptions { RootPath = dir }),
                new AppTimeZone(config, NullLogger<AppTimeZone>.Instance)),
            clock);
        return (quiz, clock);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 23, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "Crown.Tests";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
