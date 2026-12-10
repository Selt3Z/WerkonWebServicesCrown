namespace Crown.Domain.Entities;

/// <summary>Нарушение в сводке супервайзера. Вид → <see cref="StoppageActItem"/>.</summary>
public sealed class SupervisorViolation
{
    public Guid Id { get; set; }

    public Guid VisitId { get; set; }

    public SupervisorVisit Visit { get; set; } = null!;

    /// <summary>Ссылка на справочник пунктов акта (null = вручную).</summary>
    public Guid? ActItemId { get; set; }

    /// <summary>Снимок «Вид нарушения».</summary>
    public string ViolationTypeText { get; set; } = string.Empty;

    /// <summary>true = вид вне справочника.</summary>
    public bool IsManual { get; set; }

    /// <summary>Описание нарушения.</summary>
    public string? Description { get; set; }

    /// <summary>Принятые меры (Предписание, запись в журнале…).</summary>
    public string? MeasuresTaken { get; set; }

    /// <summary>Остановка работ, ч.</summary>
    public decimal StopHours { get; set; }

    /// <summary>Размер штрафа, ч.</summary>
    public decimal PenaltyHours { get; set; }

    /// <summary>Предложения по устранению.</summary>
    public string? FixProposal { get; set; }

    /// <summary>Примечание.</summary>
    public string? Note { get; set; }

    public int SortOrder { get; set; }
}
