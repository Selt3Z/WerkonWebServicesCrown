using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Candidate)]
public sealed class PbiotModel(CrownApiClient api) : PageModel
{
    [BindProperty]
    public PbiotStartRequest Input { get; set; } = new();

    public PbiotExamInfoResponse Info { get; private set; } = new();

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        return await LoadInfoAsync() ?? Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var failed = await LoadInfoAsync();
        if (failed is not null)
        {
            return failed;
        }

        var result = await api.PostAsync<PbiotStartResponse>("api/pbiot/start", Input, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error;
            return Page();
        }

        PbiotAttemptCookie.Set(HttpContext, result.Data!.AttemptId);
        return Redirect($"/pbiot/run?attempt={result.Data.AttemptId}");
    }

    private async Task<IActionResult?> LoadInfoAsync()
    {
        var result = await api.GetAsync<PbiotExamInfoResponse>(
            $"api/pbiot/info?attemptId={PbiotAttemptCookie.Get(HttpContext)}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (result.Ok && result.Data is not null)
        {
            Info = result.Data;
        }
        else
        {
            Error = result.Error;
        }

        return null;
    }
}
