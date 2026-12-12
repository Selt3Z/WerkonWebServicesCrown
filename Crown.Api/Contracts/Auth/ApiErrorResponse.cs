namespace Crown.Contracts.Auth;

public sealed class ApiErrorResponse
{
    public string? Code { get; set; }

    public List<string> Codes { get; set; } = [];

    public string Message { get; set; } = string.Empty;

    /// <summary>Технические подробности необработанной ошибки: тип, текст, SQLSTATE, место.</summary>
    public string? Details { get; set; }
}
