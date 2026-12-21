using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Тред обращения для автора.</summary>
[Authorize]
public sealed class FeedbackDetailModel(CrownApiClient api, AppTime appTime) : PageModel
{
    public FeedbackDetail? Item { get; private set; }

    /// <summary>Чужое обращение, которое админ открыл текущему пользователю.</summary>
    public bool Shared { get; private set; }

    public string? Error { get; private set; }

    [BindProperty]
    public string? ReplyBody { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id)
    {
        if (User.IsInRole(AppRoles.Administrator))
        {
            return Redirect($"/admin/feedback/{id}");
        }

        return await LoadAsync(id);
    }

    public async Task<IActionResult> OnPostReplyAsync(Guid id)
    {
        if (User.IsInRole(AppRoles.Administrator))
        {
            return Redirect($"/admin/feedback/{id}");
        }

        var body = (ReplyBody ?? string.Empty).Trim();
        if (body.Length == 0)
        {
            Error = "Укажите текст ответа.";
            await LoadAsync(id);
            return Page();
        }

        var result = await api.PostAsync<FeedbackDetail>(
            $"api/feedback/{id}/replies",
            new { Body = body },
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error ?? "Не удалось отправить ответ.";
            await LoadAsync(id);
            return Page();
        }

        TempData["Ok"] = "Ответ отправлен.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnGetDownloadAsync(Guid id, Guid attachmentId)
    {
        var url = $"api/feedback/{id}/attachments/{attachmentId}";
        var response = await api.OpenDownloadAsync(url, HttpContext.RequestAborted);
        if (response is null)
        {
            return StatusCode(502);
        }

        Response.RegisterForDispose(response);
        if (!response.IsSuccessStatusCode)
        {
            return StatusCode((int)response.StatusCode);
        }

        var stream = await response.Content.ReadAsStreamAsync(HttpContext.RequestAborted);
        var contentType = response.Content.Headers.ContentType?.ToString()
            ?? "application/octet-stream";
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? "file";
        return File(stream, contentType, fileName);
    }

    private async Task<IActionResult> LoadAsync(Guid id)
    {
        var result = await api.GetAsync<FeedbackDetail>($"api/feedback/{id}", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (result.Status == 404)
        {
            return NotFound();
        }

        if (result.Status == 403)
        {
            return Forbid();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? "Не удалось загрузить обращение.";
            return Page();
        }

        Item = result.Data;
        var me = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        Shared = Guid.TryParse(me, out var myId) && result.Data.UserId != myId;
        return Page();
    }

    public string FmtWhen(DateTimeOffset utc) => appTime.Format(utc);
}
