using System.Text.Json;
using Crown.Contracts.Common;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Settings;
using Crown.Infrastructure.Time;
using Microsoft.Extensions.Options;

namespace Crown.Infrastructure.Pbiot;

/// <summary>
/// Банк вопросов читается с диска. В памяти одна текущая попытка:
/// кандидатов не различаем, киоск один. На диск пишется только итог последней попытки.
/// </summary>
public sealed class PbiotQuizService
{
    public const int MaxErrors = 5;
    public const int MaxTextAnswerLength = 2000;

    public static readonly IReadOnlyList<string> Positions =
    [
        "Мастер КРС-ПРС",
        "Бурильщик КРС",
        "Пом.бурильщика КРС",
        "Машинист подъемного агрегата",
        "Старший оператор ПРС",
        "Оператор ПРС"
    ];

    // Запас на авто-отправку по таймеру: сеть и округление секунд.
    private static readonly TimeSpan SubmitGrace = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan EarlySubmitTolerance = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions JsonOptions = PbiotQuestionBank.JsonOptions;

    private readonly object _gate = new();
    private readonly string _bundledQuestionsPath;
    private readonly string _persistedQuestionsPath;
    private readonly string _lastAttemptPath;
    private readonly AppTimeZone _time;
    private readonly TimeProvider _clock;
    private readonly PbiotJournal _journal;
    private Attempt? _current;
    private PbiotResultResponse? _lastResult;

    public PbiotQuizService(
        IConfiguration configuration,
        IHostEnvironment environment,
        IOptions<AttachmentStorageOptions> attachments,
        AppTimeZone time,
        PbiotJournal journal,
        TimeProvider? clock = null)
    {
        _journal = journal;
        _time = time;
        _clock = clock ?? TimeProvider.System;
        _bundledQuestionsPath = ResolveBundledQuestionsPath(environment);
        _persistedQuestionsPath = ResolvePersistedQuestionsPath(configuration, attachments.Value);
        _lastAttemptPath = ResolveLastAttemptPath(configuration, attachments.Value);
    }

    public PbiotStartResponse Start(
        PbiotStartRequest request,
        int durationMinutes = AppSettingsDefaults.PbiotDurationMinutes)
    {
        var candidate = ValidateCandidate(request);
        var bank = LoadBank();
        lock (_gate)
        {
            // Повторный «Начать» с теми же данными после обрыва страницы продолжает ту же попытку,
            // таймер не сбрасываем. Другой кандидат или просроченная попытка — начинаем заново.
            if (_current is not { FinishedAtUtc: null }
                || _current.Candidate != candidate
                || IsExpired(_current))
            {
                // Длительность фиксируется на старте: смена настройки не трогает идущую попытку.
                _current = new Attempt
                {
                    StartedAtUtc = _clock.GetUtcNow(),
                    DurationMinutes = durationMinutes,
                    Candidate = candidate
                };
            }

            return new PbiotStartResponse
            {
                StartedAtUtc = _current.StartedAtUtc,
                QuestionCount = bank.Questions.Count
            };
        }
    }

    public PbiotQuizResponse GetQuiz()
    {
        var bank = LoadBank();
        lock (_gate)
        {
            if (_current is null || _current.FinishedAtUtc is not null)
            {
                throw new PbiotQuizException(ApiErrorCodes.PbiotNotStarted);
            }

            return new PbiotQuizResponse
            {
                Title = bank.Title,
                StartedAtUtc = _current.StartedAtUtc,
                RemainingSeconds = (int)Math.Max(0, (Deadline(_current) - _clock.GetUtcNow()).TotalSeconds),
                Questions = bank.Questions.Select(q => new PbiotQuestionResponse
                {
                    Id = q.Id,
                    Text = q.Text,
                    IsText = q.IsText,
                    IsMultiple = q.IsMultiple,
                    Options = q.Options.Select(o => new PbiotOptionResponse { Id = o.Id, Text = o.Text }).ToList()
                }).ToList()
            };
        }
    }

    public PbiotResultResponse Submit(IReadOnlyDictionary<string, string>? answers)
    {
        var bank = LoadBank();
        lock (_gate)
        {
            if (_current is null || _current.FinishedAtUtc is not null)
            {
                throw new PbiotQuizException(ApiErrorCodes.PbiotNotStarted);
            }

            var finished = _clock.GetUtcNow();
            // Пока время не вышло, нужны все ответы. По таймеру принимаем что есть: пропуск = ошибка.
            var timeIsUp = finished >= Deadline(_current) - EarlySubmitTolerance;
            if (!timeIsUp && (answers is null || bank.Questions.Any(q =>
                    !answers.TryGetValue(q.Id, out var chosen) || string.IsNullOrWhiteSpace(chosen))))
            {
                throw new PbiotQuizException(ApiErrorCodes.PbiotAnswersRequired);
            }

            // Отправка сильно позже дедлайна (отключили скрипт, ушли и вернулись) — ответы не засчитываем.
            var accepted = IsExpired(_current) ? null : answers;
            var correct = 0;
            var scored = 0;
            var textAnswers = new List<PbiotTextAnswerResponse>();
            for (var i = 0; i < bank.Questions.Count; i++)
            {
                var question = bank.Questions[i];
                if (question.IsText)
                {
                    var answer = accepted?.GetValueOrDefault(question.Id)?.Trim() ?? string.Empty;
                    textAnswers.Add(new PbiotTextAnswerResponse
                    {
                        Number = i + 1,
                        Question = question.Text,
                        Answer = answer.Length > MaxTextAnswerLength ? answer[..MaxTextAnswerLength] : answer
                    });
                    continue;
                }

                scored++;
                if (accepted is not null
                    && accepted.TryGetValue(question.Id, out var chosen)
                    // Несколько вариантов приходят через запятую; балл только за точный набор.
                    && new HashSet<string>(chosen.Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal)
                        .SetEquals(question.CorrectIds))
                {
                    correct++;
                }
            }

            _current.FinishedAtUtc = finished;
            var result = new PbiotResultResponse
            {
                StartedAtUtc = _current.StartedAtUtc,
                FinishedAtUtc = finished,
                CorrectCount = correct,
                QuestionCount = scored,
                TextAnswers = textAnswers,
                Passed = scored - correct <= MaxErrors,
                MaxErrors = MaxErrors,
                FullName = _current.Candidate.FullName,
                BirthDate = _current.Candidate.BirthDate,
                Position = _current.Candidate.Position
            };
            _lastResult = result;
            WriteLastAttempt(result);
            _journal.Append(result);
            return result;
        }
    }

    public PbiotResultResponse? GetLastResult()
    {
        lock (_gate)
        {
            return _lastResult;
        }
    }

    public int GetQuestionCount()
    {
        try
        {
            return LoadBank().Questions.Count;
        }
        catch (PbiotQuizException)
        {
            return 0;
        }
    }

    public bool HasActiveAttempt()
    {
        lock (_gate)
        {
            // Брошенная попытка с истёкшим временем импорт не блокирует.
            return _current is { FinishedAtUtc: null } && !IsExpired(_current);
        }
    }

    public void ReplaceBank(PbiotQuestionBank.Bank bank)
    {
        PbiotQuestionBank.Save(_persistedQuestionsPath, bank);
        lock (_gate)
        {
            // Незавершённую попытку сбрасываем: иначе ответы уйдут уже в другой банк.
            if (_current is { FinishedAtUtc: null })
            {
                _current = null;
            }
        }
    }

    private static DateTimeOffset Deadline(Attempt attempt) =>
        attempt.StartedAtUtc.AddMinutes(attempt.DurationMinutes);

    private bool IsExpired(Attempt attempt) =>
        _clock.GetUtcNow() > Deadline(attempt) + SubmitGrace;

    private Candidate ValidateCandidate(PbiotStartRequest request)
    {
        var fullName = string.Join(' ', (request.FullName ?? string.Empty)
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var today = _time.GetToday();
        if (fullName.Length is < 2 or > 150
            || request.BirthDate is not { } birthDate
            || birthDate > today.AddYears(-14)
            || birthDate < today.AddYears(-100)
            || request.Position is null
            || !Positions.Contains(request.Position))
        {
            throw new PbiotQuizException(ApiErrorCodes.PbiotCandidateInvalid);
        }

        return new Candidate(fullName, birthDate, request.Position);
    }

    private PbiotQuestionBank.Bank LoadBank()
    {
        // Импорт пишет в персистентный файл; пока его нет — штатный questions.json из образа.
        var path = File.Exists(_persistedQuestionsPath) ? _persistedQuestionsPath : _bundledQuestionsPath;
        return PbiotQuestionBank.Load(path);
    }

    private void WriteLastAttempt(PbiotResultResponse result)
    {
        var dir = Path.GetDirectoryName(_lastAttemptPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // В файле местное время приложения — проктору так проще переписать в анкету, если файл откроют.
        var payload = new
        {
            fullName = result.FullName,
            birthDate = result.BirthDate,
            position = result.Position,
            passed = result.Passed,
            startedAt = _time.TimeZoneInfo is { } zone
                ? TimeZoneInfo.ConvertTime(result.StartedAtUtc, zone)
                : result.StartedAtUtc,
            finishedAt = TimeZoneInfo.ConvertTime(result.FinishedAtUtc, _time.TimeZoneInfo),
            correctCount = result.CorrectCount,
            questionCount = result.QuestionCount,
            score = $"{result.CorrectCount}/{result.QuestionCount}",
            textAnswers = result.TextAnswers
        };
        File.WriteAllText(_lastAttemptPath, JsonSerializer.Serialize(payload, JsonOptions));
    }

    private static string ResolveBundledQuestionsPath(IHostEnvironment environment)
    {
        var besideApp = Path.Combine(AppContext.BaseDirectory, "Pbiot", "questions.json");
        if (File.Exists(besideApp))
        {
            return besideApp;
        }

        return Path.Combine(environment.ContentRootPath, "Pbiot", "questions.json");
    }

    private static string ResolvePersistedQuestionsPath(
        IConfiguration configuration,
        AttachmentStorageOptions attachments)
    {
        var configured = configuration["Pbiot:QuestionsPath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return Path.Combine(attachments.RootPath, "pbiot", "questions.json");
    }

    private static string ResolveLastAttemptPath(IConfiguration configuration, AttachmentStorageOptions attachments)
    {
        var configured = configuration["Pbiot:LastAttemptPath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return Path.Combine(attachments.RootPath, "pbiot", "last-attempt.json");
    }

    private sealed record Candidate(string FullName, DateOnly BirthDate, string Position);

    private sealed class Attempt
    {
        public required Candidate Candidate { get; init; }

        public required int DurationMinutes { get; init; }

        public DateTimeOffset StartedAtUtc { get; set; }

        public DateTimeOffset? FinishedAtUtc { get; set; }
    }
}

public sealed class PbiotQuizException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
