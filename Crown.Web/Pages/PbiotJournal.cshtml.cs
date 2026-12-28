using System.Security.Cryptography;
using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Candidate)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PbiotJournalModel(CrownApiClient api, AppTime appTime, IDataProtectionProvider protection) : PageModel
{
    // Чтобы не держать пароль в HTML открытого журнала, кладём в форму удаления зашифрованный токен на время.
    private readonly ITimeLimitedDataProtector _protector =
        protection.CreateProtector("Crown.PbiotJournal").ToTimeLimitedDataProtector();
    [BindProperty]
    public string? Password { get; set; }

    public PbiotJournalResponse? Journal { get; private set; }

    public string? Error { get; private set; }

    public string? DeleteToken { get; private set; }

    public string FormatTime(DateTimeOffset value) => appTime.Format(value);

    public void OnGet()
    {
    }

    public Task<IActionResult> OnPostAsync() => OpenAsync();

    public async Task<IActionResult> OnPostDeleteAsync(Guid id, string? token)
    {
        try
        {
            Password = _protector.Unprotect(token ?? string.Empty);
        }
        catch (CryptographicException)
        {
            Error = "Журнал открыт слишком давно. Введите пароль ещё раз.";
            return Page();
        }

        var deleted = await api.PostAsync<NoContent>(
            "api/pbiot/journal/delete",
            new PbiotJournalDeleteRequest { Id = id, Password = Password },
            HttpContext.RequestAborted);
        if (deleted.IsUnauthorized)
        {
            return Challenge();
        }

        var page = await OpenAsync();
        if (!deleted.Ok)
        {
            Error = deleted.Error;
        }

        return page;
    }

    private async Task<IActionResult> OpenAsync()
    {
        var result = await api.PostAsync<PbiotJournalResponse>(
            "api/pbiot/journal",
            new PbiotJournalRequest { Password = Password },
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (result.Ok && result.Data is not null)
        {
            Journal = result.Data;
            DeleteToken = _protector.Protect(Password ?? string.Empty, TimeSpan.FromMinutes(30));
        }
        else
        {
            Error = result.Error;
        }

        return Page();
    }
}
