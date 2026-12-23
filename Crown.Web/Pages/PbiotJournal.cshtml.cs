using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Candidate)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class PbiotJournalModel(CrownApiClient api, AppTime appTime) : PageModel
{
    [BindProperty]
    public string? Password { get; set; }

    public PbiotJournalResponse? Journal { get; private set; }

    public string? Error { get; private set; }

    public string FormatTime(DateTimeOffset value) => appTime.Format(value);

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostAsync()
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
        }
        else
        {
            Error = result.Error;
        }

        return Page();
    }
}
