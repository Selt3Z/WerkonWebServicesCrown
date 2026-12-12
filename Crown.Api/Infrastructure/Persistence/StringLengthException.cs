namespace Crown.Infrastructure.Persistence;

/// <summary>Строка длиннее лимита колонки. Middleware отдаёт это как 400, а не как 500.</summary>
public sealed class StringLengthException(string message) : Exception(message);
