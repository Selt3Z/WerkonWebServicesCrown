using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Administrator)]
public sealed class AdminFeedbackDetailModel(CrownApiClient api, AppTime appTime) : PageModel
{
    public FeedbackDetail? Item { get; private set; }

    public List<FeedbackViewerItem> Viewers { get; private set; } = [];

    public List<FeedbackShareCandidate> Candidates { get; private set; } = [];

    public string? Error { get; private set; }

    [BindProperty]
    public string? ReplyBody { get; set; }

    [BindProperty]
    public Guid ViewerUserId { get; set; }

    public async Task<IActionResult> OnGetAsync(Guid id) => await LoadAsync(id);

    public async Task<IActionResult> OnPostDeleteAsync(Guid id)
    {
        var result = await api.DeleteAsync($"api/feedback/{id}", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error ?? "Не удалось удалить обращение.";
            await LoadAsync(id);
            return Page();
        }

        TempData["Ok"] = "Обращение удалено.";
        return Redirect("/admin/feedback");
    }

    public async Task<IActionResult> OnPostShareAsync(Guid id)
    {
        if (ViewerUserId == Guid.Empty)
        {
            Error = "Выберите пользователя.";
            await LoadAsync(id);
            return Page();
        }

        var result = await api.PostAsync<FeedbackViewerItem>(
            $"api/feedback/{id}/viewers",
            new { UserId = ViewerUserId },
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error ?? "Не удалось открыть доступ.";
            await LoadAsync(id);
            return Page();
        }

        TempData["Ok"] = "Доступ открыт.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostRevokeAsync(Guid id, Guid viewerUserId)
    {
        var result = await api.DeleteAsync(
            $"api/feedback/{id}/viewers/{viewerUserId}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error ?? "Не удалось закрыть доступ.";
            await LoadAsync(id);
            return Page();
        }

        TempData["Ok"] = "Доступ закрыт.";
        return RedirectToPage(new { id });
    }

    public async Task<IActionResult> OnPostReplyAsync(Guid id)
    {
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

        TempData["Ok"] = "Ответ отправлен пользователю.";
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

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? "Не удалось загрузить обращение.";
            return Page();
        }

        Item = result.Data;

        var viewers = await api.GetAsync<List<FeedbackViewerItem>>(
            $"api/feedback/{id}/viewers",
            HttpContext.RequestAborted);
        if (viewers.IsUnauthorized)
        {
            return Challenge();
        }

        Viewers = viewers.Data ?? [];

        var candidates = await api.GetAsync<List<FeedbackShareCandidate>>(
            "api/feedback/share-candidates",
            HttpContext.RequestAborted);
        if (candidates.IsUnauthorized)
        {
            return Challenge();
        }

        var taken = Viewers.Select(x => x.UserId).ToHashSet();
        taken.Add(result.Data.UserId);
        Candidates = (candidates.Data ?? [])
            .Where(x => !taken.Contains(x.Id))
            .ToList();
        return Page();
    }

    public string FmtWhen(DateTimeOffset utc) => appTime.Format(utc);
}
