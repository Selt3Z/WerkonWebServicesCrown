using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Кому какие подразделения доступны как исполнитель при подаче заявки.</summary>
[Authorize(Roles = AppRoles.Administrator)]
public sealed class ExecutorAccessModel(CrownApiClient api) : PageModel
{
    public ExecutorAccess Data { get; private set; } = new();

    [BindProperty]
    public List<RowInput> Rows { get; set; } = [];

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync();

    public async Task<IActionResult> OnPostAsync()
    {
        var result = await api.PutAsync<NoContent>(
            "api/executor-access",
            new UpdateExecutorAccessRequest
            {
                Users = Rows.Select(r => new UpdateExecutorAccessRow { UserId = r.UserId, ExecutorIds = r.ExecutorIds }).ToList()
            },
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error;
            return await LoadAsync();
        }

        TempData["Ok"] = "Доступ к исполнителям сохранён.";
        return RedirectToPage();
    }

    private async Task<IActionResult> LoadAsync()
    {
        var result = await api.GetAsync<ExecutorAccess>("api/executor-access", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? "Не удалось загрузить доступ к исполнителям.";
            return Page();
        }

        Data = result.Data;
        return Page();
    }

    public sealed class RowInput
    {
        public Guid UserId { get; set; }

        public List<Guid> ExecutorIds { get; set; } = [];
    }
}
