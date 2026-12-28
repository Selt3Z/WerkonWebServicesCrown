namespace Crown.Contracts.ExecutorAccess;

public sealed class ExecutorAccessResponse
{
    /// <summary>Столбцы — активные подразделения-исполнители.</summary>
    public List<ExecutorAccessExecutor> Executors { get; set; } = [];

    /// <summary>Строки — пользователи, кроме администраторов и служебных.</summary>
    public List<ExecutorAccessUser> Users { get; set; } = [];
}

public sealed class ExecutorAccessExecutor
{
    public Guid Id { get; set; }

    public string DisplayName { get; set; } = string.Empty;
}

public sealed class ExecutorAccessUser
{
    public Guid UserId { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    public string Role { get; set; } = string.Empty;

    public string? BrigadeWorkshop { get; set; }

    public bool IsActive { get; set; }

    /// <summary>Есть ограничение. Иначе доступны все исполнители.</summary>
    public bool Restricted { get; set; }

    public List<Guid> ExecutorIds { get; set; } = [];
}

public sealed class UpdateExecutorAccessRequest
{
    public List<UpdateExecutorAccessRow> Users { get; set; } = [];
}

public sealed class UpdateExecutorAccessRow
{
    public Guid UserId { get; set; }

    public List<Guid> ExecutorIds { get; set; } = [];
}
