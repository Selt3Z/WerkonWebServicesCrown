using Crown.Contracts.Import;

namespace Crown.Contracts.BrigadeRating;

public sealed class SupervisorViolationResponse
{
    public Guid Id { get; set; }
    public Guid? ActItemId { get; set; }
    public string ViolationTypeText { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public string? Description { get; set; }
    public string? MeasuresTaken { get; set; }
    public decimal StopHours { get; set; }
    public decimal PenaltyHours { get; set; }
    public string? FixProposal { get; set; }
    public string? Note { get; set; }
    public int SortOrder { get; set; }
}

public class SupervisorVisitListItemResponse
{
    public Guid Id { get; set; }
    public Guid BrigadeUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public string BrigadeNumber { get; set; } = string.Empty;
    public string WellNumber { get; set; } = string.Empty;
    public string? OilField { get; set; }
    public string? Workshop { get; set; }
    public string? Enterprise { get; set; }
    public string? RepairCode { get; set; }
    public string? WorkType { get; set; }
    public string? WorkDuringVisit { get; set; }
    public DateOnly VisitDate { get; set; }
    public TimeOnly? StartedAt { get; set; }
    public TimeOnly? EndedAt { get; set; }
    public string SupervisorName { get; set; } = string.Empty;
    public int ViolationCount { get; set; }
    public decimal TotalStopHours { get; set; }
    public decimal TotalPenaltyHours { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class SupervisorVisitDetailResponse : SupervisorVisitListItemResponse
{
    public List<SupervisorViolationResponse> Violations { get; set; } = [];
}

public sealed class SupervisorVisitsPageResponse
{
    public List<SupervisorVisitListItemResponse> Items { get; set; } = [];
    public bool HasMore { get; set; }
    public string Period { get; set; } = "month";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int EarliestYear { get; set; }
}

public sealed class SaveSupervisorViolationRequest
{
    public Guid? ActItemId { get; set; }
    public string? ViolationTypeText { get; set; }
    public bool IsManual { get; set; }
    public string? Description { get; set; }
    public string? MeasuresTaken { get; set; }
    public decimal StopHours { get; set; }
    public decimal PenaltyHours { get; set; }
    public string? FixProposal { get; set; }
    public string? Note { get; set; }
}

public sealed class SaveSupervisorVisitRequest
{
    public Guid BrigadeUserId { get; set; }
    public string? WellNumber { get; set; }
    public string? OilField { get; set; }
    public string? Workshop { get; set; }
    public string? Enterprise { get; set; }
    public string? RepairCode { get; set; }
    public string? WorkType { get; set; }
    public string? WorkDuringVisit { get; set; }
    public DateOnly VisitDate { get; set; }
    public TimeOnly? StartedAt { get; set; }
    public TimeOnly? EndedAt { get; set; }
    public string? SupervisorName { get; set; }
    public List<SaveSupervisorViolationRequest> Violations { get; set; } = [];
}

/// <summary>Commit импорта сводки супервайзера. Индексы столбцов с 0.</summary>
public sealed class SupervisorSummaryImportCommitRequest
{
    public string FileBase64 { get; set; } = string.Empty;

    public int? WellNumberColumn { get; set; }
    public int? OilFieldColumn { get; set; }
    public int? WorkshopColumn { get; set; }
    public int? EnterpriseColumn { get; set; }
    public int? ContractorColumn { get; set; }
    public int? BrigadeColumn { get; set; }
    public int? RepairCodeColumn { get; set; }
    public int? WorkTypeColumn { get; set; }
    public int? WorkDuringVisitColumn { get; set; }
    public int? VisitDateColumn { get; set; }
    public int? StartedAtColumn { get; set; }
    public int? EndedAtColumn { get; set; }
    public int? SupervisorColumn { get; set; }
    /// <summary>Необязателен: пустая ячейка / несмапленный столбец — визит без нарушений.</summary>
    public int? ViolationTypeColumn { get; set; }
    public int? DescriptionColumn { get; set; }
    public int? MeasuresTakenColumn { get; set; }
    public int? StopHoursColumn { get; set; }
    public int? PenaltyHoursColumn { get; set; }
    public int? FixProposalColumn { get; set; }
    public int? NoteColumn { get; set; }
}

/// <summary>Сухой прогон импорта сводки СВ — до записи в БД.</summary>
public sealed class SupervisorSummaryImportAnalyzeResponse
{
    /// <summary>Непустых строк данных в файле (после шапки).</summary>
    public int TotalRows { get; set; }

    /// <summary>Подрядчик без «мастернефть» — при импорте будут в «пропущено».</summary>
    public int SkipNotMasterneft { get; set; }

    /// <summary>Строки с ошибками валидации (бригада, дата и т.д.).</summary>
    public int ErrorRows { get; set; }

    /// <summary>Строки мастернефть без ошибок (пойдут в визиты).</summary>
    public int OkRows { get; set; }

    /// <summary>Ожидаемое число новых визитов (группы скважина+бригада+дата+…).</summary>
    public int EstimatedVisits { get; set; }

    /// <summary>Уже есть в БД — при импорте дадут ошибку duplicate.</summary>
    public int DuplicateVisits { get; set; }

    /// <summary>Уникальные значения бригады, которых нет в системе.</summary>
    public List<string> MissingBrigades { get; set; } = [];

    public List<SpreadsheetImportRowError> SampleErrors { get; set; } = [];
}
