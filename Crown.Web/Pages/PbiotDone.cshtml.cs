using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Candidate)]
public sealed class PbiotDoneModel(CrownApiClient api, AppTime appTime) : PageModel
{
    public PbiotResultResponse? Result { get; private set; }

    public string StartedAtText { get; private set; } = "—";

    public string FinishedAtText { get; private set; } = "—";

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync(Guid? attempt)
    {
        attempt ??= PbiotAttemptCookie.Get(HttpContext);
        var result = await api.GetAsync<PbiotResultResponse>(
            $"api/pbiot/result?attemptId={attempt ?? Guid.Empty}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return Redirect("/pbiot");
        }

        Result = result.Data;
        StartedAtText = appTime.Format(result.Data.StartedAtUtc);
        FinishedAtText = appTime.Format(result.Data.FinishedAtUtc);
        return Page();
    }
}
