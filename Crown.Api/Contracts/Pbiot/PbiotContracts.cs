namespace Crown.Contracts.Pbiot;

public sealed class PbiotSettingsResponse
{
    public string UserName { get; set; } = "test";

    public bool PasswordSet { get; set; }

    public int QuestionCount { get; set; }

    public int DurationMinutes { get; set; }

    public int MaxErrors { get; set; }
}

public sealed class UpdatePbiotMaxErrorsRequest
{
    public int? MaxErrors { get; set; }
}

public sealed class UpdatePbiotDurationRequest
{
    public int? DurationMinutes { get; set; }
}

public sealed class PbiotQuestionImportRequest
{
    public string FileBase64 { get; set; } = string.Empty;

    /// <summary>true — файл JSON, номера столбцов не используются.</summary>
    public bool IsJson { get; set; }

    public int? QuestionColumn { get; set; }

    public int? IdColumn { get; set; }

    public int? CorrectColumn { get; set; }

    /// <summary>Индексы столбцов вариантов с 0, по порядку A/B/C…</summary>
    public List<int?> OptionColumns { get; set; } = [];
}

public sealed class PbiotQuestionImportCommitResponse
{
    public int QuestionCount { get; set; }
}

public sealed class UpdatePbiotPasswordRequest
{
    public string? Password { get; set; }

    public string? ConfirmPassword { get; set; }
}

public sealed class PbiotQuizResponse
{
    public string Title { get; set; } = string.Empty;

    public Guid AttemptId { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    /// <summary>Остаток по часам сервера: часы на ПК киоска могут врать.</summary>
    public int RemainingSeconds { get; set; }

    public List<PbiotQuestionResponse> Questions { get; set; } = [];
}

public sealed class PbiotQuestionResponse
{
    public string Id { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;

    /// <summary>Свободный ответ в текстовом поле, в счёт не входит.</summary>
    public bool IsText { get; set; }

    /// <summary>Можно отметить несколько вариантов.</summary>
    public bool IsMultiple { get; set; }

    public List<PbiotOptionResponse> Options { get; set; } = [];
}

public sealed class PbiotOptionResponse
{
    public string Id { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}

public sealed class PbiotCancelRequest
{
    public Guid AttemptId { get; set; }
}

public sealed class PbiotJournalDeleteRequest
{
    public Guid Id { get; set; }

    /// <summary>Пароль проктора (учётки test).</summary>
    public string? Password { get; set; }
}

public sealed class PbiotSubmitRequest
{
    public Guid AttemptId { get; set; }

    /// <summary>Ключ — id вопроса, значение — id выбранного варианта.</summary>
    public Dictionary<string, string> Answers { get; set; } = new(StringComparer.Ordinal);
}

public sealed class PbiotResultResponse
{
    /// <summary>Id записи журнала.</summary>
    public Guid Id { get; set; }

    /// <summary>Тест отменён, не завершён: счёта и результата нет.</summary>
    public bool Cancelled { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }

    public DateTimeOffset FinishedAtUtc { get; set; }

    public int CorrectCount { get; set; }

    public int QuestionCount { get; set; }

    public bool Passed { get; set; }

    public int MaxErrors { get; set; }

    public string FullName { get; set; } = string.Empty;

    public DateOnly BirthDate { get; set; }

    public string Position { get; set; } = string.Empty;

    public List<PbiotTextAnswerResponse> TextAnswers { get; set; } = [];
}

public sealed class PbiotTextAnswerResponse
{
    /// <summary>Номер вопроса в тесте.</summary>
    public int Number { get; set; }

    public string Question { get; set; } = string.Empty;

    public string Answer { get; set; } = string.Empty;
}

public sealed class PbiotJournalRequest
{
    public string? Password { get; set; }
}

public sealed class PbiotJournalResponse
{
    public List<PbiotResultResponse> Items { get; set; } = [];

    public string ExcelBase64 { get; set; } = string.Empty;
}

public sealed class PbiotStartRequest
{
    public string? FullName { get; set; }

    public DateOnly? BirthDate { get; set; }

    public string? Position { get; set; }
}

public sealed class PbiotExamInfoResponse
{
    public List<string> Positions { get; set; } = [];

    public int DurationMinutes { get; set; }

    public int MaxErrors { get; set; }

    /// <summary>Идущая попытка этого браузера; null — её нет.</summary>
    public Guid? ActiveAttemptId { get; set; }

    public string? ActiveCandidateName { get; set; }
}

public sealed class PbiotStartResponse
{
    public Guid AttemptId { get; set; }

    public DateTimeOffset StartedAtUtc { get; set; }

    public int QuestionCount { get; set; }
}
