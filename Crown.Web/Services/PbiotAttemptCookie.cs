namespace Crown.Web.Services;

/// <summary>
/// Помнит попытку этого браузера, чтобы на /pbiot/run можно было вернуться без параметра в адресе.
/// </summary>
public static class PbiotAttemptCookie
{
    private const string Name = "Crown.PbiotAttempt";

    public static void Set(HttpContext context, Guid attemptId) =>
        context.Response.Cookies.Append(Name, attemptId.ToString(), new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Path = "/pbiot"
        });

    public static Guid? Get(HttpContext context) =>
        Guid.TryParse(context.Request.Cookies[Name], out var id) ? id : null;
}
