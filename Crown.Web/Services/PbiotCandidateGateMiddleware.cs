using Crown.Web.Models;

namespace Crown.Web.Services;

/// <summary>
/// Учётка test видит только экраны теста и выход. Прямой URL на заявки не открывает Crown.
/// </summary>
public sealed class PbiotCandidateGateMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true
            && context.User.IsInRole(AppRoles.Candidate)
            && !IsAllowed(context.Request.Path))
        {
            context.Response.Redirect("/pbiot");
            return;
        }

        await next(context);
    }

    private static bool IsAllowed(PathString path)
    {
        return path.StartsWithSegments("/pbiot")
            || path.StartsWithSegments("/logout")
            || path.StartsWithSegments("/error")
            || path.StartsWithSegments("/brand-logo");
    }
}
