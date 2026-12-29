namespace Crown.Domain.Entities;

/// <summary>История правки отметки. У мастера комментарий обязателен, у распорядителя может быть пустым.</summary>
public sealed class TimesheetMarkChange
{
    public Guid Id { get; set; }

    public Guid PersonId { get; set; }

    public DateOnly WorkDate { get; set; }

    public string? OldCode { get; set; }

    public string? NewCode { get; set; }

    public string? Comment { get; set; }

    public Guid ChangedByUserId { get; set; }

    public DateTime ChangedAtUtc { get; set; }
}
