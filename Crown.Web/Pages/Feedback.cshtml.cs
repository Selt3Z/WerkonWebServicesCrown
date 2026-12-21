using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Список обращений текущего пользователя.</summary>
[Authorize]
public sealed class FeedbackModel(CrownApiClient api, AppTime appTime) : PageModel
{
    public List<FeedbackListItem> Items { get; private set; } = [];

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (User.IsInRole(AppRoles.Administrator))
        {
            return Redirect("/admin/feedback");
        }

        var result = await api.GetAsync<List<FeedbackListItem>>("api/feedback/mine", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? "Не удалось загрузить обращения.";
            return Page();
        }

        Items = result.Data;
        return Page();
    }

    public string FmtWhen(DateTimeOffset utc) => appTime.Format(utc);

    public static string StatusLabel(FeedbackListItem item)
    {
        if (item.Shared)
        {
            return "Открыт доступ";
        }

        return item.AwaitingStaff
            ? "Ожидает ответа"
            : item.HasStaffReply
                ? "Есть ответ"
                : "Отправлено";
    }
}
