namespace Crown.Infrastructure.Api;

/// <summary>
/// Cookie-сессия: мутации только с того же host, если браузер прислал Origin.
/// SameSite=Lax уже режет часть CSRF; Origin закрывает оставшиеся cross-site POST.
/// </summary>
public sealed class SameOriginMutationMiddleware
{
    private readonly RequestDelegate _next;

    public SameOriginMutationMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var method = context.Request.Method;
        if (HttpMethods.IsGet(method)
            || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method)
            || HttpMethods.IsTrace(method))
        {
            await _next(context);
            return;
        }

        var origin = context.Request.Headers.Origin.ToString();
        if (!string.IsNullOrWhiteSpace(origin)
            && Uri.TryCreate(origin, UriKind.Absolute, out var originUri)
            && !string.Equals(originUri.Host, context.Request.Host.Host, StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await _next(context);
    }
}
