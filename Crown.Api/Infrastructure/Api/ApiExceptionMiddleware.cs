using System.Text;
using Crown.Contracts.Common;
using Crown.Infrastructure.Api;
using Npgsql;

public sealed class ApiExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ApiExceptionMiddleware> _logger;
    private readonly IHostEnvironment _environment;

    public ApiExceptionMiddleware(
        RequestDelegate next,
        ILogger<ApiExceptionMiddleware> logger,
        IHostEnvironment environment)
    {
        _next = next;
        _logger = logger;
        _environment = environment;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Crown.Infrastructure.Persistence.StringLengthException ex)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new Crown.Contracts.Auth.ApiErrorResponse
            {
                Code = "field_too_long",
                Codes = ["field_too_long"],
                Message = ex.Message
            });
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException ex)
            when (ex.InnerException is PostgresException { SqlState: "22001" })
        {
            // Запасной путь, если длина всё же дошла до PostgreSQL.
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsJsonAsync(new Crown.Contracts.Auth.ApiErrorResponse
            {
                Code = "field_too_long",
                Codes = ["field_too_long"],
                Message = "Значение длиннее допустимого для этого поля."
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled API exception for {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            var body = ApiErrors.FromCode(ApiErrorCodes.InternalServerError);
            // В проде наружу только код: стек/SQLSTATE остаются в логе.
            if (_environment.IsDevelopment())
            {
                body.Details = Describe(ex, context);
            }

            await context.Response.WriteAsJsonAsync(body);
        }
    }

    /// <summary>Короткая цепочка исключения для экрана: без строки подключения и без полного стека.</summary>
    private static string Describe(Exception ex, HttpContext context)
    {
        var sb = new StringBuilder();
        sb.Append(context.Request.Method).Append(' ').Append(context.Request.Path);

        for (var current = ex; current is not null; current = current.InnerException)
        {
            sb.Append('\n').Append(current.GetType().Name).Append(": ").Append(current.Message);
            if (current is PostgresException pg)
            {
                sb.Append("\nSQLSTATE ").Append(pg.SqlState);
                if (!string.IsNullOrWhiteSpace(pg.TableName))
                {
                    sb.Append(", таблица ").Append(pg.TableName);
                }

                if (!string.IsNullOrWhiteSpace(pg.ColumnName))
                {
                    sb.Append(", колонка ").Append(pg.ColumnName);
                }

                if (!string.IsNullOrWhiteSpace(pg.ConstraintName))
                {
                    sb.Append(", ограничение ").Append(pg.ConstraintName);
                }

                if (!string.IsNullOrWhiteSpace(pg.Detail))
                {
                    sb.Append('\n').Append(pg.Detail);
                }
            }
        }

        var frames = (ex.StackTrace ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(line => line.Contains("Crown.", StringComparison.Ordinal))
            .Take(8);
        foreach (var frame in frames)
        {
            sb.Append('\n').Append(frame);
        }

        var text = sb.ToString();
        return text.Length <= 1800 ? text : text[..1800];
    }
}
