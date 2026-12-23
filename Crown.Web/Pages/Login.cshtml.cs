using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

public sealed class LoginModel(CrownApiClient api) : PageModel
{
    [BindProperty]
    public string UserName { get; set; } = string.Empty;

    [BindProperty]
    public string Password { get; set; } = string.Empty;

    [BindProperty(SupportsGet = true)]
    public string? ReturnUrl { get; set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        // Уже вошли — на главную/returnUrl. Учётка test сразу на экран теста.
        var current = await api.GetCurrentUserAsync(HttpContext.RequestAborted);
        if (current is not null)
        {
            return LocalRedirect(SafeReturnUrl(current));
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (string.IsNullOrWhiteSpace(UserName) || string.IsNullOrWhiteSpace(Password))
        {
            Error = "Введите логин и пароль.";
            return Page();
        }

        var outcome = await api.LoginAsync(UserName.Trim(), Password, HttpContext.RequestAborted);
        if (!outcome.Success)
        {
            Error = outcome.Error;
            Password = string.Empty;
            return Page();
        }

        // Set-Cookie от API уже скопирован в ответ браузеру внутри LoginAsync.
        if (outcome.User?.Roles.Contains(AppRoles.Candidate) != true)
        {
            await SyncThemeCookieAsync();
        }

        return LocalRedirect(SafeReturnUrl(outcome.User));
    }

    private async Task SyncThemeCookieAsync()
    {
        var settings = await api.GetAsync<SettingsResponse>("api/settings", HttpContext.RequestAborted);
        var theme = settings.Ok && !string.IsNullOrWhiteSpace(settings.Data?.Theme)
            ? settings.Data!.Theme
            : "light";
        Response.Cookies.Append(
            SettingsModel.ThemeCookieName,
            theme,
            new CookieOptions
            {
                Path = "/",
                HttpOnly = false,
                IsEssential = true,
                MaxAge = TimeSpan.FromDays(400),
                SameSite = SameSiteMode.Lax
            });
    }

    /// <summary>Защита от open redirect: только локальные пути. Test не пускаем дальше /pbiot.</summary>
    private string SafeReturnUrl(CurrentUserResponse? user = null)
    {
        if (user?.Roles.Contains(AppRoles.Candidate) == true)
        {
            return LocalUrl.IsLocal(ReturnUrl)
                && ReturnUrl!.StartsWith("/pbiot", StringComparison.OrdinalIgnoreCase)
                ? ReturnUrl
                : "/pbiot";
        }

        return LocalUrl.IsLocal(ReturnUrl) ? ReturnUrl! : "/";
    }
}
