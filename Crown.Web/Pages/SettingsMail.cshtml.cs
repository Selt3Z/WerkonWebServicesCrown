using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Administrator)]
public sealed class SettingsMailModel(CrownApiClient api) : PageModel
{
    [BindProperty]
    public SmtpSettingsResponse Input { get; set; } = new();

    [BindProperty]
    public string? Password { get; set; }

    public bool PasswordSet { get; private set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        return await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await api.PutAsync<SmtpSettingsResponse>(
            "api/settings/smtp",
            new UpdateSmtpSettingsRequest
            {
                Host = Input.Host,
                Port = Input.Port,
                UseSsl = Input.UseSsl,
                User = Input.User,
                From = Input.From,
                Password = string.IsNullOrWhiteSpace(Password) ? null : Password
            },
            HttpContext.RequestAborted);

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error;
            PasswordSet = Input.PasswordSet;
            return Page();
        }

        TempData["Ok"] = "Настройки почты сохранены.";
        return Redirect("/settings/mail");
    }

    private async Task<IActionResult> LoadAsync()
    {
        var result = await api.GetAsync<SmtpSettingsResponse>("api/settings/smtp", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error;
            return Page();
        }

        Input = result.Data;
        PasswordSet = result.Data.PasswordSet;
        return Page();
    }
}
