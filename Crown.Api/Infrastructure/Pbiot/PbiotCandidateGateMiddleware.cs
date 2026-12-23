using Crown.Infrastructure.Identity;

namespace Crown.Infrastructure.Pbiot;

/// <summary>
/// Учётка test не бизнес-пользователь. Даже при дыре в [Authorize] пускаем только тест и выход.
/// </summary>
public sealed class PbiotCandidateGateMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && context.User.IsInRole(AppRoles.Candidate)
            && !IsAllowed(context.Request.Path))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }

    private static bool IsAllowed(PathString path)
    {
        return path.StartsWithSegments("/api/pbiot")
            || path.StartsWithSegments("/api/auth/me")
            || path.StartsWithSegments("/api/auth/logout");
    }
}
