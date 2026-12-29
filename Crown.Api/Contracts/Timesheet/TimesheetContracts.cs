namespace Crown.Contracts.Timesheet;

public sealed class TimesheetMonthResponse
{
    public Guid OwnerUserId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public bool CanEditFreely { get; set; }
    public int CommentMinLength { get; set; }
    public List<TimesheetPersonRow> People { get; set; } = [];
    public List<TimesheetChangeRow> Changes { get; set; } = [];
}

public sealed class TimesheetPersonRow
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Position { get; set; }
    public string? TabNumber { get; set; }
    public bool HasNorm { get; set; }
    public List<TimesheetDayMark> Days { get; set; } = [];
}

public sealed class TimesheetDayMark
{
    public int Day { get; set; }
    public string Code { get; set; } = string.Empty;
}

public sealed class TimesheetChangeRow
{
    public Guid PersonId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public DateOnly WorkDate { get; set; }
    public string? OldCode { get; set; }
    public string? NewCode { get; set; }
    public string? Comment { get; set; }
    public string ChangedBy { get; set; } = string.Empty;
    public DateTime ChangedAtUtc { get; set; }
}

public sealed class SaveTimesheetRequest
{
    public Guid? OwnerUserId { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public List<SaveTimesheetMark> Marks { get; set; } = [];
}

public sealed class SaveTimesheetMark
{
    public Guid PersonId { get; set; }
    public int Day { get; set; }
    public string? Code { get; set; }
    public string? Comment { get; set; }
}
