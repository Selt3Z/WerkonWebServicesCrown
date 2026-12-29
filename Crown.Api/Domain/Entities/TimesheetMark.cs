namespace Crown.Domain.Entities;

/// <summary>Отметка табеля за один день. Пустой код в базе не храним — строку удаляем.</summary>
public sealed class TimesheetMark
{
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    public DateOnly WorkDate { get; set; }

    /// <summary>1 — дневная смена, 2 — смена с ночными часами, В — выходной, ДП — день в пути.</summary>
    public string Code { get; set; } = string.Empty;

    public DateTime UpdatedAtUtc { get; set; }

    public Guid UpdatedByUserId { get; set; }
}
