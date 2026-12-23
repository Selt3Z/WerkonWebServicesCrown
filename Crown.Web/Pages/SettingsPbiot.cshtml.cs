using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Administrator)]
public sealed class SettingsPbiotModel(CrownApiClient api) : PageModel
{
    [BindProperty]
    public string? Password { get; set; }

    [BindProperty]
    public string? ConfirmPassword { get; set; }

    [BindProperty]
    public int? DurationMinutes { get; set; }

    [BindProperty]
    public int? MaxErrors { get; set; }

    public string UserName { get; private set; } = "test";

    public bool PasswordSet { get; private set; }

    public int QuestionCount { get; private set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        return await LoadAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await api.PutAsync<PbiotSettingsResponse>(
            "api/settings/pbiot/password",
            new UpdatePbiotPasswordRequest
            {
                Password = Password,
                ConfirmPassword = ConfirmPassword
            },
            HttpContext.RequestAborted);

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error;
            await LoadAsync();
            Password = string.Empty;
            ConfirmPassword = string.Empty;
            return Page();
        }

        TempData["Ok"] = "Пароль учётки test сохранён.";
        return Redirect("/settings/pbiot");
    }

    /// <summary>Одна кнопка на два лимита теста: продолжительность и допустимые ошибки.</summary>
    public async Task<IActionResult> OnPostLimitsAsync()
    {
        var result = await api.PutAsync<PbiotSettingsResponse>(
            "api/settings/pbiot/duration",
            new UpdatePbiotDurationRequest { DurationMinutes = DurationMinutes },
            HttpContext.RequestAborted);

        // Ошибки сохраняем только после успешного сохранения времени, чтобы не потерять первую ошибку.
        if (result.Ok && result.Data is not null)
        {
            result = await api.PutAsync<PbiotSettingsResponse>(
                "api/settings/pbiot/max-errors",
                new UpdatePbiotMaxErrorsRequest { MaxErrors = MaxErrors },
                HttpContext.RequestAborted);
        }

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error;
            return await LoadAsync();
        }

        TempData["Ok"] = "Параметры теста сохранены.";
        return Redirect("/settings/pbiot");
    }

    public async Task<IActionResult> OnPostImportPreviewAsync(IFormFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return new JsonResult(new { error = "file_required", message = "Выберите файл." }) { StatusCode = 400 };
        }

        var result = await api.UploadFileAsync<SpreadsheetImportPreview>(
            "api/settings/pbiot/questions/preview",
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

    public async Task<IActionResult> OnPostImportAnalyzeAsync([FromBody] PbiotQuestionImportRequest body)
    {
        var result = await api.PostAsync<SpreadsheetImportAnalyzeResult>(
            "api/settings/pbiot/questions/analyze",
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

    public async Task<IActionResult> OnPostImportCommitAsync([FromBody] PbiotQuestionImportRequest body)
    {
        var result = await api.PostAsync<PbiotQuestionImportCommitResponse>(
            "api/settings/pbiot/questions/commit",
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

    private async Task<IActionResult> LoadAsync()
    {
        var result = await api.GetAsync<PbiotSettingsResponse>("api/settings/pbiot", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? Error;
            return Page();
        }

        UserName = result.Data.UserName;
        PasswordSet = result.Data.PasswordSet;
        QuestionCount = result.Data.QuestionCount;
        DurationMinutes = result.Data.DurationMinutes;
        MaxErrors = result.Data.MaxErrors;
        return Page();
    }
}
