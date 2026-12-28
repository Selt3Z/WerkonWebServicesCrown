namespace Crown.Domain.Entities;

/// <summary>
/// Каким подразделениям пользователь может направлять заявки.
/// Нет ни одной записи — ограничений нет, доступны все исполнители.
/// Одна запись с ExecutorUserId = Guid.Empty — ограничение есть, не отмечен никто.
/// </summary>
public sealed class UserExecutorAccess
{
    public Guid UserId { get; set; }

    public Guid ExecutorUserId { get; set; }
}
