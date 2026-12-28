using System.Text.Json;
using Crown.Contracts.Common;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Settings;
using Crown.Infrastructure.Time;
using Microsoft.Extensions.Options;

namespace Crown.Infrastructure.Pbiot;

/// <summary>
/// Банк вопросов читается с диска. Попытки живут в памяти и различаются по Id:
/// под одной учёткой test одновременно тестируется сколько угодно кандидатов.
/// На диск пишутся итоги: последний отдельно и все в журнал.
/// </summary>
public sealed class PbiotQuizService
{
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

    private static readonly JsonSerializerOptions JsonOptions = PbiotQuestionBank.JsonOptions;

    private readonly object _gate = new();
    private readonly string _bundledQuestionsPath;
    private readonly string _persistedQuestionsPath;
    private readonly string _lastAttemptPath;
    private readonly AppTimeZone _time;
    private readonly TimeProvider _clock;
    private readonly PbiotJournal _journal;
    private readonly Dictionary<Guid, Attempt> _attempts = [];
    // Старые попытки выкидываем из памяти, итоги к этому времени уже в журнале.
    private static readonly TimeSpan AttemptRetention = TimeSpan.FromHours(24);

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
        int durationMinutes = AppSettingsDefaults.PbiotDurationMinutes,
        int maxErrors = AppSettingsDefaults.PbiotMaxErrors)
    {
        var candidate = ValidateCandidate(request);
        var bank = LoadBank();
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            foreach (var old in _attempts.Where(a => now - a.Value.StartedAtUtc > AttemptRetention).ToList())
            {
                _attempts.Remove(old.Key);
            }

            // Повторный «Начать» с теми же данными после обрыва страницы продолжает ту же попытку,
            // таймер не сбрасываем. Другой кандидат получает свою, чужие не трогаем.
            var attempt = _attempts.Values.FirstOrDefault(a => IsActive(a) && a.Candidate == candidate);
            if (attempt is null)
            {
                // Длительность и лимит ошибок фиксируются на старте: смена настройки не трогает идущий тест.
                attempt = new Attempt
                {
                    StartedAtUtc = now,
                    DurationMinutes = durationMinutes,
                    MaxErrors = maxErrors,
                    Candidate = candidate
                };
                _attempts[attempt.Id] = attempt;
            }

            return new PbiotStartResponse
            {
                AttemptId = attempt.Id,
                StartedAtUtc = attempt.StartedAtUtc,
                QuestionCount = bank.Questions.Count
            };
        }
    }

    public PbiotQuizResponse GetQuiz(Guid attemptId)
    {
        var bank = LoadBank();
        lock (_gate)
        {
            var attempt = Unfinished(attemptId);
            return new PbiotQuizResponse
            {
                Title = bank.Title,
                AttemptId = attempt.Id,
                StartedAtUtc = attempt.StartedAtUtc,
                RemainingSeconds = (int)Math.Max(0, (Deadline(attempt) - _clock.GetUtcNow()).TotalSeconds),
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

    public PbiotResultResponse Submit(Guid attemptId, IReadOnlyDictionary<string, string>? answers)
    {
        var bank = LoadBank();
        lock (_gate)
        {
            var attempt = Unfinished(attemptId);
            var finished = _clock.GetUtcNow();
            // Неполные ответы принимаются всегда (кандидат подтверждает это в окне): пропуск = ошибка.
            // Отправка сильно позже дедлайна (отключили скрипт, ушли и вернулись) — ответы не засчитываем.
            var accepted = IsExpired(attempt) ? null : answers;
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

            attempt.FinishedAtUtc = finished;
            var result = new PbiotResultResponse
            {
                Id = Guid.NewGuid(),
                StartedAtUtc = attempt.StartedAtUtc,
                FinishedAtUtc = finished,
                CorrectCount = correct,
                QuestionCount = scored,
                TextAnswers = textAnswers,
                Passed = scored - correct <= attempt.MaxErrors,
                MaxErrors = attempt.MaxErrors,
                FullName = attempt.Candidate.FullName,
                BirthDate = attempt.Candidate.BirthDate,
                Position = attempt.Candidate.Position
            };
            attempt.Result = result;
            WriteLastAttempt(result);
            _journal.Append(result);
            return result;
        }
    }

    public PbiotResultResponse? GetResult(Guid attemptId)
    {
        lock (_gate)
        {
            return _attempts.GetValueOrDefault(attemptId)?.Result;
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

    /// <summary>Отмена без результата: в журнал пишется, кто и когда начал и отменил.</summary>
    public void Cancel(Guid attemptId)
    {
        lock (_gate)
        {
            if (_attempts.GetValueOrDefault(attemptId) is { FinishedAtUtc: null } attempt)
            {
                _attempts.Remove(attemptId);
                _journal.Append(new PbiotResultResponse
                {
                    Id = Guid.NewGuid(),
                    Cancelled = true,
                    StartedAtUtc = attempt.StartedAtUtc,
                    FinishedAtUtc = _clock.GetUtcNow(),
                    MaxErrors = attempt.MaxErrors,
                    FullName = attempt.Candidate.FullName,
                    BirthDate = attempt.Candidate.BirthDate,
                    Position = attempt.Candidate.Position
                });
            }
        }
    }

    /// <summary>ФИО по идущей попытке; null — её нет, она завершена или просрочена.</summary>
    public string? GetActiveCandidateName(Guid attemptId)
    {
        lock (_gate)
        {
            return _attempts.GetValueOrDefault(attemptId) is { } attempt && IsActive(attempt)
                ? attempt.Candidate.FullName
                : null;
        }
    }

    public bool HasActiveAttempt()
    {
        lock (_gate)
        {
            // Брошенная попытка с истёкшим временем импорт не блокирует.
            return _attempts.Values.Any(IsActive);
        }
    }

    public void ReplaceBank(PbiotQuestionBank.Bank bank)
    {
        PbiotQuestionBank.Save(_persistedQuestionsPath, bank);
        lock (_gate)
        {
            // Незавершённые попытки сбрасываем: иначе ответы уйдут уже в другой банк.
            foreach (var unfinished in _attempts.Where(a => a.Value.FinishedAtUtc is null).ToList())
            {
                _attempts.Remove(unfinished.Key);
            }
        }
    }

    private static DateTimeOffset Deadline(Attempt attempt) =>
        attempt.StartedAtUtc.AddMinutes(attempt.DurationMinutes);

    private bool IsExpired(Attempt attempt) =>
        _clock.GetUtcNow() > Deadline(attempt) + SubmitGrace;

    private bool IsActive(Attempt attempt) => attempt.FinishedAtUtc is null && !IsExpired(attempt);

    private Attempt Unfinished(Guid attemptId) =>
        _attempts.GetValueOrDefault(attemptId) is { FinishedAtUtc: null } attempt
            ? attempt
            : throw new PbiotQuizException(ApiErrorCodes.PbiotNotStarted);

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
        public Guid Id { get; } = Guid.NewGuid();

        public required Candidate Candidate { get; init; }

        public required int DurationMinutes { get; init; }

        public required int MaxErrors { get; init; }

        public PbiotResultResponse? Result { get; set; }

        public DateTimeOffset StartedAtUtc { get; set; }

        public DateTimeOffset? FinishedAtUtc { get; set; }
    }
}

public sealed class PbiotQuizException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
