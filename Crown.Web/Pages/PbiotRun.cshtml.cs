using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize(Roles = AppRoles.Candidate)]
public sealed class PbiotRunModel(CrownApiClient api) : PageModel
{
    [BindProperty]
    public Dictionary<string, string> Answers { get; set; } = new(StringComparer.Ordinal);

    // Из адреса или скрытого поля: у каждой вкладки своя попытка. Без параметра — последняя из cookie.
    [BindProperty(Name = "attempt", SupportsGet = true)]
    public Guid? AttemptId { get; set; }

    [BindProperty]
    public string? Password { get; set; }

    public PbiotQuizResponse? Quiz { get; private set; }

    public string? Error { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        return await LoadQuizAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var load = await LoadQuizAsync();
        if (Quiz is null)
        {
            // Уже отправлен из другой вкладки — покажем результат; отменён — done вернёт на старт.
            return load is RedirectResult ? Redirect($"/pbiot/done?attempt={AttemptId}") : load;
        }

        // Полноту ответов проверяет API: по истечении времени принимается и неполная форма.
        // Словарь биндит только первое значение, поэтому чекбоксы собираем из формы сами.
        foreach (var question in Quiz.Questions.Where(q => q.IsMultiple))
        {
            Answers[question.Id] = string.Join(',', Request.Form[$"Answers[{question.Id}]"].ToArray());
        }

        // Пустое текстовое поле биндится как null — такие ответы не отправляем.
        var filled = Answers
            .Where(a => !string.IsNullOrWhiteSpace(a.Value))
            .ToDictionary(a => a.Key, a => a.Value, StringComparer.Ordinal);

        var result = await api.PostAsync<PbiotResultResponse>(
            "api/pbiot/submit",
            new PbiotSubmitRequest { AttemptId = Quiz.AttemptId, Answers = filled },
            HttpContext.RequestAborted);

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error;
            return Page();
        }

        return Redirect($"/pbiot/done?attempt={Quiz.AttemptId}");
    }

    // Вызывается из диалога в шапке через fetch: при неверном пароле заполненные ответы не теряются.
    public async Task<IActionResult> OnPostCancelAsync()
    {
        var result = await api.PostAsync<NoContent>(
            "api/pbiot/cancel",
            new PbiotCancelRequest { AttemptId = AttemptId ?? Guid.Empty, Password = Password },
            HttpContext.RequestAborted);

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        return result.Ok
            ? new OkResult()
            : new JsonResult(new { message = result.Error }) { StatusCode = 400 };
    }

    private async Task<IActionResult> LoadQuizAsync()
    {
        AttemptId ??= PbiotAttemptCookie.Get(HttpContext);
        var result = await api.GetAsync<PbiotQuizResponse>(
            $"api/pbiot/quiz?attemptId={AttemptId ?? Guid.Empty}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return Redirect("/pbiot");
        }

        Quiz = result.Data;
        return Page();
    }
}
