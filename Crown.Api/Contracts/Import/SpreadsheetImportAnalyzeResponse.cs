namespace Crown.Contracts.Import;

/// <summary>Сухой прогон импорта — счётчики до записи в базу.</summary>
public sealed class SpreadsheetImportAnalyzeResponse
{
    public int TotalRows { get; set; }

    /// <summary>Строки, которые импорт создаст (для ОКН — новые проверки, без склеенных строк).</summary>
    public int OkRows { get; set; }

    public int Skipped { get; set; }

    public int Errors { get; set; }

    /// <summary>Строки ОКН, которые допишутся в уже принятое предписание.</summary>
    public int MergedRows { get; set; }

    public int Duplicates { get; set; }

    public List<string> MissingBrigades { get; set; } = [];

    public List<string> MissingLocations { get; set; } = [];

    public List<SpreadsheetImportRowError> SampleErrors { get; set; } = [];
}
