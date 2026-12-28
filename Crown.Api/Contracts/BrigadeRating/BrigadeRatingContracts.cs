namespace Crown.Contracts.BrigadeRating;

/// <summary>Участник рейтинга = Department с CanViewBrigadeRating.</summary>
public sealed class BrigadeParticipantResponse
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;

    /// <summary>Цех бригады (для формы проверок — подставляется в поле «Цех»).</summary>
    public string? Workshop { get; set; }

    /// <summary>Номер бригады.</summary>
    public string? Number { get; set; }
}

public sealed class StoppageActItemResponse
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }

    /// <summary>Сколько раз пункт использован в остановках + проверках (только на list page).</summary>
    public int? UsageCount { get; set; }
}

/// <summary>Запись, в которой использован пункт справочника.</summary>
public sealed class StoppageActItemUsageResponse
{
    public string Source { get; set; } = string.Empty;
    public Guid RecordId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public DateOnly ReportDate { get; set; }
    public string Brigade { get; set; } = string.Empty;
    public int? SequenceNo { get; set; }
    public string? Comment { get; set; }
    public bool? IsResolved { get; set; }
}

public sealed class SaveStoppageActItemRequest
{
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Слить несколько пунктов справочника в один с новым текстом.</summary>
public sealed class MergeStoppageActItemsRequest
{
    public List<Guid> Ids { get; set; } = [];
    public string Text { get; set; } = string.Empty;
}

public sealed class MergeStoppageActItemsResponse
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public int MergedCount { get; set; }
    public int UsageUpdated { get; set; }
}

public sealed class StoppageWorkItemResponse
{
    public Guid Id { get; set; }
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public int SortOrder { get; set; }
}

public sealed class SaveStoppageWorkItemRequest
{
    public string Text { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
}

/// <summary>Результат импорта справочника пунктов акта / выполняемых работ.</summary>
public sealed class CatalogLinesImportResponse
{
    public int Parsed { get; set; }
    public int Imported { get; set; }
    public int SkippedDuplicates { get; set; }
}

/// <summary>Сухой прогон импорта справочника пунктов акта / работ.</summary>
public sealed class CatalogLinesImportAnalyzeResponse
{
    public int Parsed { get; set; }
    public int WouldImport { get; set; }
    public int SkippedDuplicates { get; set; }
}

/// <summary>Админ: полная очистка справочника пунктов акта / работ.</summary>
public sealed class ClearBrigadeCatalogRequest
{
    /// <summary>Должно быть ровно «ОЧИСТИТЬ».</summary>
    public string? Confirmation { get; set; }

    /// <summary>Текущий пароль администратора.</summary>
    public string? Password { get; set; }
}

public sealed class ClearBrigadeCatalogResponse
{
    public int Deleted { get; set; }
}

/// <summary>Страница справочника пунктов акта (поиск + пейджинг).</summary>
public sealed class StoppageActItemsListResponse
{
    public List<StoppageActItemResponse> Items { get; set; } = [];
    public int Total { get; set; }
}

/// <summary>Страница справочника выполняемых работ.</summary>
public sealed class StoppageWorkItemsListResponse
{
    public List<StoppageWorkItemResponse> Items { get; set; } = [];
    public int Total { get; set; }
}

public sealed class StoppageRemarkResponse
{
    public Guid Id { get; set; }
    public Guid? ActItemId { get; set; }
    public string Text { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public bool IsResolved { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public int SortOrder { get; set; }
}

public class BrigadeStoppageListItemResponse
{
    public Guid Id { get; set; }
    public DateOnly ReportDate { get; set; }
    public Guid BrigadeUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public string MasterName { get; set; } = string.Empty;
    public Guid? MasterPersonId { get; set; }
    public string StoppedByName { get; set; } = string.Empty;
    public Guid? StoppedByUserId { get; set; }
    public Guid? StoppedByPersonId { get; set; }
    public TimeOnly StoppedAt { get; set; }
    public TimeOnly? RestartedAt { get; set; }
    public decimal Hours { get; set; }
    public string WorkDescription { get; set; } = string.Empty;
    public Guid? WorkItemId { get; set; }
    public bool IsWorkManual { get; set; } = true;
    public string? Notes { get; set; }
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }
}

public sealed class BrigadeStoppageDetailResponse : BrigadeStoppageListItemResponse
{
    public List<StoppageRemarkResponse> Remarks { get; set; } = [];
}

/// <summary>Страница списка остановок с периодом и пагинацией.</summary>
public sealed class BrigadeStoppagesPageResponse
{
    public List<BrigadeStoppageListItemResponse> Items { get; set; } = [];
    public bool HasMore { get; set; }
    public string Period { get; set; } = "month";
    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int EarliestYear { get; set; }
}

public sealed class SaveStoppageRemarkRequest
{
    public Guid? Id { get; set; }
    public Guid? ActItemId { get; set; }
    /// <summary>Ручной текст (если IsManual / без ActItemId).</summary>
    public string Text { get; set; } = string.Empty;
    /// <summary>Комментарий к пункту из справочника.</summary>
    public string Comment { get; set; } = string.Empty;
    public bool IsManual { get; set; }
    public bool IsResolved { get; set; }
}

/// <summary>Создание заказчика из формы остановки/проверки: только название.</summary>
public sealed class CreateRatingCustomerRequest
{
    public string? DisplayName { get; set; }
}

public sealed class SaveBrigadeStoppageRequest
{
    public Guid BrigadeUserId { get; set; }
    public DateOnly ReportDate { get; set; }
    public string? MasterName { get; set; }
    /// <summary>Мастер из персонала бригады; MasterName берётся из FullName.</summary>
    public Guid? MasterPersonId { get; set; }
    public Guid? StoppedByUserId { get; set; }
    /// <summary>Кто остановил из персонала бригады; StoppedByName = FullName.</summary>
    public Guid? StoppedByPersonId { get; set; }
    public string? StoppedByName { get; set; }
    public TimeOnly StoppedAt { get; set; }
    public TimeOnly? RestartedAt { get; set; }
    /// <summary>Ручной текст работы (если IsWorkManual).</summary>
    public string WorkDescription { get; set; } = string.Empty;
    public Guid? WorkItemId { get; set; }
    public bool IsWorkManual { get; set; } = true;
    public string? Notes { get; set; }
    public List<SaveStoppageRemarkRequest> Remarks { get; set; } = [];
}

public sealed class SetRemarkResolvedRequest
{
    public bool IsResolved { get; set; }
}

public sealed class BrigadeRatingDashboardResponse
{
    /// <summary>today | month | year | custom</summary>
    public string Period { get; set; } = "month";

    /// <summary>Год самой старой остановки в области видимости (для селекта).</summary>
    public int EarliestYear { get; set; }

    public DateOnly PeriodStart { get; set; }
    public DateOnly PeriodEnd { get; set; }
    public int StoppageCount { get; set; }

    /// <summary>Пункты акта по остановкам (не путать с Claim*).</summary>
    public int RemarkCount { get; set; }
    public int ResolvedRemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }
    public decimal TotalHours { get; set; }

    /// <summary>Доля устранённых пунктов остановок, 0–100.</summary>
    public decimal ResolutionRatePercent { get; set; }

    /// <summary>Средняя длительность остановки (часы), только со временем пуска.</summary>
    public decimal AverageHours { get; set; }

    /// <summary>Нарушения: остановки + проверки/ППК + сводка СВ.</summary>
    public int ClaimCount { get; set; }
    public int ResolvedClaimCount { get; set; }
    public int UnresolvedClaimCount { get; set; }
    public decimal ClaimResolutionRatePercent { get; set; }
    /// <summary>Проверки без ППК плюс записи сводки СВ.</summary>
    public int InspectionCount { get; set; }

    /// <summary>Число записей ППК за период.</summary>
    public int PpkCount { get; set; }

    /// <summary>Число записей с флагом УПП (проверки и ППК).</summary>
    public int UppCount { get; set; }

    /// <summary>Число проверок ПДК за период.</summary>
    public int PdkCount { get; set; }

    /// <summary>Число проверок ОКН за период.</summary>
    public int OknCount { get; set; }

    public BrigadeRatingPeriodComparisonResponse PeriodComparison { get; set; } = new();
    public List<BrigadeDailyTrendPointResponse> DailyTrend { get; set; } = [];
    public List<StopperTopItemResponse> TopStoppers { get; set; } = [];
    public List<BrigadeRankItemResponse> BrigadeRanking { get; set; } = [];

    /// <summary>Топ нарушений (остановки + проверки/ППК + сводка СВ).</summary>
    public List<RemarkTopItemResponse> TopClaims { get; set; } = [];

    /// <summary>Устарело: то же, что TopClaims (совместимость).</summary>
    public List<RemarkTopItemResponse> TopRemarks { get; set; } = [];

    public List<WorkTopItemResponse> TopWorks { get; set; } = [];

    /// <summary>Топ работ по сумме часов простоя (остановки).</summary>
    public List<WorkTopItemResponse> TopWorksByHours { get; set; } = [];

    public List<BrigadeStoppageListItemResponse> Stoppages { get; set; } = [];
}

public sealed class BrigadeRatingPeriodComparisonResponse
{
    public DateOnly PreviousPeriodStart { get; set; }
    public DateOnly PreviousPeriodEnd { get; set; }
    public int PreviousStoppageCount { get; set; }
    public int PreviousRemarkCount { get; set; }
    public int PreviousResolvedRemarkCount { get; set; }
    public int PreviousUnresolvedRemarkCount { get; set; }
    public decimal PreviousTotalHours { get; set; }
    public decimal PreviousResolutionRatePercent { get; set; }
    public decimal PreviousAverageHours { get; set; }
    public int PreviousClaimCount { get; set; }
    public int PreviousResolvedClaimCount { get; set; }
    public int PreviousUnresolvedClaimCount { get; set; }
    public decimal PreviousClaimResolutionRatePercent { get; set; }
    public int PreviousInspectionCount { get; set; }
}

public sealed class BrigadeDailyTrendPointResponse
{
    public DateOnly Date { get; set; }
    public string Label { get; set; } = string.Empty;
    public int StoppageCount { get; set; }
    public decimal Hours { get; set; }
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }

    /// <summary>Нарушения в бакете: пункты остановок + проверки/ППК + сводка СВ.</summary>
    public int ClaimCount { get; set; }
}

public sealed class StopperTopItemResponse
{
    public string Name { get; set; } = string.Empty;
    public int StoppageCount { get; set; }
    public decimal TotalHours { get; set; }
}

public sealed class BrigadeRankItemResponse
{
    public Guid BrigadeUserId { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public string MasterName { get; set; } = string.Empty;

    /// <summary>Цех бригады — для раскраски имени.</summary>
    public string? Workshop { get; set; }

    public int StoppageCount { get; set; }

    /// <summary>Пункты остановок.</summary>
    public int RemarkCount { get; set; }
    public int UnresolvedRemarkCount { get; set; }

    /// <summary>Все нарушения: остановки + проверки/ППК + сводка СВ.</summary>
    public int ClaimCount { get; set; }
    public int UnresolvedClaimCount { get; set; }
    public int ResolvedClaimCount { get; set; }

    /// <summary>Проверки без ППК плюс записи сводки СВ за период.</summary>
    public int InspectionCount { get; set; }

    /// <summary>Число записей ППК за период.</summary>
    public int PpkCount { get; set; }

    /// <summary>Число записей с флагом УПП.</summary>
    public int UppCount { get; set; }

    /// <summary>Число нарушений сводки СВ с PenaltyHours &gt; 0.</summary>
    public int PenaltyCount { get; set; }

    /// <summary>Сумма «Размер штрафа, ч» из сводки СВ.</summary>
    public decimal PenaltyHours { get; set; }

    /// <summary>Часы остановок (без штрафов СВ).</summary>
    public decimal TotalHours { get; set; }

    /// <summary>Больше = хуже: часы остановок + часы штрафов сводки СВ.</summary>
    public decimal Score { get; set; }
}

public sealed class RemarkTopItemResponse
{
    public string Text { get; set; } = string.Empty;
    public int Count { get; set; }
}

public sealed class WorkTopItemResponse
{
    public string Text { get; set; } = string.Empty;
    public int Count { get; set; }
    /// <summary>Сумма часов простоя по этой работе (для TopWorksByHours).</summary>
    public decimal TotalHours { get; set; }
}

/// <summary>Детали строки топа (связанные остановки/проверки).</summary>
public sealed class BrigadeTopDetailsResponse
{
    public string Kind { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public List<BrigadeTopDetailItemResponse> Items { get; set; } = [];
}

public sealed class BrigadeTopDetailItemResponse
{
    /// <summary>stoppage | inspection</summary>
    public string Source { get; set; } = string.Empty;
    public Guid Id { get; set; }
    public DateOnly ReportDate { get; set; }
    public string BrigadeName { get; set; } = string.Empty;
    public decimal? Hours { get; set; }
    public string? Summary { get; set; }
    /// <summary>Вид проверки: Supervising / Pdk / Pbiot / Ppk.</summary>
    public string? InspectionKind { get; set; }
}
