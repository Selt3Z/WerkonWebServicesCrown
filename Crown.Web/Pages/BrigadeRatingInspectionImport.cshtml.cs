using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Импорт проверок (Супервайзинг / ПДК / ПБиОТ) из xlsx с сопоставлением столбцов.</summary>
[Authorize]
public sealed class BrigadeRatingInspectionImportModel(CrownApiClient api) : PageModel
{
    private bool CanAccess =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanViewBrigadeRatingClaim)?.Value == "1"
        || User.FindFirst(CrownAuthHandler.CanOperateBrigadeRatingClaim)?.Value == "1";

    public bool CanEnter =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanOperateBrigadeRatingClaim)?.Value == "1";

    [BindProperty(SupportsGet = true)]
    public string Kind { get; set; } = "supervising";

    public BrigadeInspectionKind InspectionKind { get; private set; }

    public string Title { get; private set; } = "Проверки";

    public string KindSlug { get; private set; } = "supervising";

    public string ApiKind { get; private set; } = "Supervising";

    public bool IsSupervisingProfile { get; private set; }

    public IActionResult OnGet()
    {
        if (!CanAccess || !CanEnter)
        {
            return Forbid();
        }

        if (!TryResolve(Kind, out var kind, out var title, out var slug, out var apiKind))
        {
            return NotFound();
        }

        InspectionKind = kind;
        Title = title;
        KindSlug = slug;
        ApiKind = apiKind;
        IsSupervisingProfile = BrigadeRatingInspectionsModel.IsSupervisingProfile(kind);
        return Page();
    }

    public async Task<IActionResult> OnPostImportPreviewAsync(IFormFile? file)
    {
        if (!CanEnter)
        {
            return Forbid();
        }

        if (!TryResolve(Kind, out _, out _, out _, out _))
        {
            return NotFound();
        }

        if (file is null || file.Length == 0)
        {
            return new JsonResult(new { error = "file_required", message = "Выберите файл." }) { StatusCode = 400 };
        }

        var result = await api.UploadFileAsync<SpreadsheetImportPreview>(
            "api/brigade-rating/inspections/import/preview",
            file,
            "file",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return new JsonResult(new { error = "preview_failed", message = result.Error ?? "Ошибка чтения файла." })
            {
                StatusCode = 400
            };
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    public async Task<IActionResult> OnPostImportAnalyzeAsync([FromBody] SpreadsheetImportCommitRequest body)
    {
        if (!CanEnter)
        {
            return Forbid();
        }

        if (!TryResolve(Kind, out _, out _, out _, out var apiKind))
        {
            return NotFound();
        }

        body.InspectionKind = apiKind;
        var result = await api.PostAsync<SpreadsheetImportAnalyzeResult>(
            "api/brigade-rating/inspections/import/analyze",
            body,
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return new JsonResult(new { error = "analyze_failed", message = result.Error ?? "Ошибка проверки." })
            {
                StatusCode = 400
            };
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    public async Task<IActionResult> OnPostImportCommitAsync([FromBody] SpreadsheetImportCommitRequest body)
    {
        if (!CanEnter)
        {
            return Forbid();
        }

        if (!TryResolve(Kind, out _, out _, out _, out var apiKind))
        {
            return NotFound();
        }

        body.InspectionKind = apiKind;
        var result = await api.PostAsync<SpreadsheetImportCommitResult>(
            "api/brigade-rating/inspections/import/commit",
            body,
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return new JsonResult(new { error = "commit_failed", message = result.Error ?? "Ошибка импорта." })
            {
                StatusCode = 400
            };
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    private static bool TryResolve(
        string? slug,
        out BrigadeInspectionKind kind,
        out string title,
        out string kindSlug,
        out string apiKind)
    {
        switch ((slug ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "supervising":
            case "super":
                kind = BrigadeInspectionKind.Supervising;
                title = "Супервайзинг";
                kindSlug = "supervising";
                apiKind = "Supervising";
                return true;
            case "pdk":
                kind = BrigadeInspectionKind.Pdk;
                title = "ПДК";
                kindSlug = "pdk";
                apiKind = "Pdk";
                return true;
            case "okn":
                kind = BrigadeInspectionKind.Okn;
                title = "ОКН";
                kindSlug = "okn";
                apiKind = "Okn";
                return true;
            case "pbiot":
                kind = BrigadeInspectionKind.Pbiot;
                title = "ПБиОТ";
                kindSlug = "pbiot";
                apiKind = "Pbiot";
                return true;
            default:
                kind = default;
                title = string.Empty;
                kindSlug = string.Empty;
                apiKind = string.Empty;
                return false;
        }
    }
}
