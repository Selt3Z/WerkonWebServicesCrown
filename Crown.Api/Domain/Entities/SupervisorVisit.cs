namespace Crown.Domain.Entities;

/// <summary>
/// Визит супервайзера (строка сводки). Бригада = пользователь роли Brigade.
/// Нарушения — дочерние <see cref="SupervisorViolation"/> (вид → справочник пунктов акта); список может быть пустым.
/// </summary>
public sealed class SupervisorVisit
{
    public Guid Id { get; set; }

    public Guid BrigadeUserId { get; set; }

    /// <summary>Снимок названия бригады.</summary>
    public string BrigadeName { get; set; } = string.Empty;

    /// <summary>Снимок номера бригады.</summary>
    public string BrigadeNumberSnapshot { get; set; } = string.Empty;

    /// <summary>№ скважины.</summary>
    public string WellNumber { get; set; } = string.Empty;

    /// <summary>Месторождение.</summary>
    public string? OilField { get; set; }

    public string? Workshop { get; set; }

    /// <summary>Предприятие.</summary>
    public string? Enterprise { get; set; }

    /// <summary>Подрядчик.</summary>
    public string? Contractor { get; set; }

    /// <summary>Шифр ремонта.</summary>
    public string? RepairCode { get; set; }

    /// <summary>Вид работ.</summary>
    public string? WorkType { get; set; }

    /// <summary>Работа бригады на время проверки.</summary>
    public string? WorkDuringVisit { get; set; }

    public DateOnly VisitDate { get; set; }

    public TimeOnly? StartedAt { get; set; }

    public TimeOnly? EndedAt { get; set; }

    /// <summary>ФИО супервайзера (свободный текст).</summary>
    public string SupervisorName { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public List<SupervisorViolation> Violations { get; set; } = [];
}
