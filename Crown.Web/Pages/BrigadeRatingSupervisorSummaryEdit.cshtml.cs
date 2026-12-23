using System.Globalization;
using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Данные для общей разметки формы визита (страница «Добавить» и страница правки визита).</summary>
public sealed record SupervisorVisitFormView(
    BrigadeRatingSupervisorSummaryEditModel.VisitFormInput Input,
    IReadOnlyList<BrigadeParticipant> Brigades,
    IReadOnlyList<StoppageActItem> ActItems,
    Guid? Id = null,
    string? SavedUrl = null,
    bool Hidden = false)
{
    public bool IsEdit => Id is not null;

    public string CancelUrl => "/brigade-rating/supervisor-summary";
}

/// <summary>Форма визита супервайзера + нарушения (catalog-picker пунктов акта).</summary>
[Authorize]
public sealed class BrigadeRatingSupervisorSummaryEditModel(CrownApiClient api, AppTime time) : PageModel
{
    private bool CanEnter =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanOperateBrigadeRatingClaim)?.Value == "1";

    [BindProperty(SupportsGet = true)]
    public Guid? Id { get; set; }

    [BindProperty]
    public VisitFormInput Input { get; set; } = new();

    public List<BrigadeParticipant> Brigades { get; private set; } = [];

    public List<StoppageActItem> ActItems { get; private set; } = [];

    public string? Error { get; private set; }

    public string? Success { get; private set; }

    public string? SavedUrl { get; private set; }

    public bool IsEdit => Id is not null;

    public string PageTitle => IsEdit ? "Визит супервайзера" : "Добавить";

    public string CancelUrl => "/brigade-rating/supervisor-summary";

    public SupervisorVisitFormView FormView => new(Input, Brigades, ActItems, Id, SavedUrl);

    public string TodayIso => time.GetToday().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static readonly string[] MeasurePresets =
    [
        "Предписание",
        "Запись в журнале",
        "Устное замечание",
        "Остановка работ",
        "Объяснительная"
    ];

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanEnter)
        {
            return Forbid();
        }

        if (Id is Guid id)
        {
            var result = await api.GetAsync<SupervisorVisitDetail>(
                $"api/brigade-rating/supervisor-summary/{id}",
                HttpContext.RequestAborted);
            if (result.IsUnauthorized)
            {
                return Challenge();
            }

            if (!result.Ok || result.Data is null)
            {
                return NotFound();
            }

            Input = FromDetail(result.Data);
        }
        else
        {
            // Новый визит заводится на общей форме «Добавить».
            return Redirect("/brigade-rating/stoppage?type=supervisor");
        }

        return await RenderAsync();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        if (!CanEnter)
        {
            return Forbid();
        }

        if (Input.BrigadeUserId == Guid.Empty)
        {
            return await FailAsync("Выберите бригаду.");
        }

        if (string.IsNullOrWhiteSpace(Input.WellNumber))
        {
            return await FailAsync("Укажите скважину.");
        }

        if (Input.VisitDate == default)
        {
            return await FailAsync("Укажите дату посещения.");
        }

        if (string.IsNullOrWhiteSpace(Input.SupervisorName))
        {
            return await FailAsync("Укажите супервайзера.");
        }

        TimeOnly? startedAt = null;
        if (!string.IsNullOrWhiteSpace(Input.StartedAtText))
        {
            if (!TimeOnly.TryParse(Input.StartedAtText.Trim(), CultureInfo.InvariantCulture, out var s)
                && !TimeOnly.TryParse(Input.StartedAtText.Trim(), CultureInfo.GetCultureInfo("ru-RU"), out s))
            {
                return await FailAsync("Некорректное время начала.");
            }

            startedAt = s;
        }

        TimeOnly? endedAt = null;
        if (!string.IsNullOrWhiteSpace(Input.EndedAtText))
        {
            if (!TimeOnly.TryParse(Input.EndedAtText.Trim(), CultureInfo.InvariantCulture, out var e)
                && !TimeOnly.TryParse(Input.EndedAtText.Trim(), CultureInfo.GetCultureInfo("ru-RU"), out e))
            {
                return await FailAsync("Некорректное время окончания.");
            }

            endedAt = e;
        }

        var payload = new SaveSupervisorVisitRequest
        {
            BrigadeUserId = Input.BrigadeUserId,
            WellNumber = Input.WellNumber,
            OilField = Clean(Input.OilField),
            Workshop = Clean(Input.Workshop),
            Enterprise = Clean(Input.Enterprise),
            RepairCode = Clean(Input.RepairCode),
            WorkType = Clean(Input.WorkType),
            WorkDuringVisit = Clean(Input.WorkDuringVisit),
            VisitDate = Input.VisitDate,
            StartedAt = startedAt,
            EndedAt = endedAt,
            SupervisorName = Input.SupervisorName,
            Violations = (Input.Violations ?? [])
                .Select(v =>
                {
                    var measures = string.Equals(v.MeasuresTakenPreset, "__other__", StringComparison.Ordinal)
                        ? Clean(v.MeasuresTakenOther)
                        : Clean(v.MeasuresTakenPreset);
                    return new SaveSupervisorViolationRequest
                    {
                        ActItemId = v.ActItemId is Guid aid && aid != Guid.Empty && !v.IsManual ? aid : null,
                        ViolationTypeText = Clean(v.ViolationTypeText),
                        IsManual = v.IsManual || v.ActItemId is null || v.ActItemId == Guid.Empty,
                        Description = Clean(v.Description),
                        MeasuresTaken = measures,
                        StopHours = v.StopHours,
                        PenaltyHours = v.PenaltyHours,
                        FixProposal = Clean(v.FixProposal),
                        Note = Clean(v.Note)
                    };
                })
                // Пустые строки не шлём: после удаления последнего нарушения визит остаётся.
                .Where(v => !IsEmptyViolation(v))
                .ToList()
        };

        var wasEdit = Id is not null;
        var result = Id is Guid id
            ? await api.PutAsync<SupervisorVisitDetail>($"api/brigade-rating/supervisor-summary/{id}", payload, HttpContext.RequestAborted)
            : await api.PostAsync<SupervisorVisitDetail>("api/brigade-rating/supervisor-summary", payload, HttpContext.RequestAborted);

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return await FailAsync(result.Error ?? "Не удалось сохранить визит.");
        }

        Input = FromDetail(result.Data);
        Id = result.Data.Id;
        ModelState.Clear();
        Success = wasEdit ? "Визит обновлён." : "Визит добавлен.";
        SavedUrl = $"/brigade-rating/supervisor-summary/edit/{result.Data.Id}";
        return await RenderAsync();
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (!CanEnter || Id is not Guid id)
        {
            return Forbid();
        }

        var result = await api.DeleteAsync($"api/brigade-rating/supervisor-summary/{id}", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error ?? "Не удалось удалить.";
            return await RenderAsync();
        }

        return Redirect("/brigade-rating/supervisor-summary");
    }

    public async Task<IActionResult> OnGetCatalogSearchAsync(string? q = null, int take = 40)
    {
        if (!CanEnter)
        {
            return Forbid();
        }

        take = Math.Clamp(take, 1, 100);
        var url = UiHelpers.BuildUrl(
            "api/brigade-rating/act-items",
            ("activeOnly", "true"),
            ("take", take.ToString()),
            ("skip", "0"),
            ("q", string.IsNullOrWhiteSpace(q) ? null : q.Trim()));
        var result = await api.GetAsync<StoppageActItemsList>(url, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            return StatusCode(result.Status > 0 ? result.Status : 502);
        }

        var items = (result.Data?.Items ?? []).Select(x => new { id = x.Id, text = x.Text });
        return new JsonResult(items);
    }

    private async Task<IActionResult> FailAsync(string message)
    {
        Error = message;
        return await RenderAsync();
    }

    private async Task<IActionResult> RenderAsync()
    {
        var brigades = await api.GetAsync<List<BrigadeParticipant>>(
            "api/brigade-rating/brigades",
            HttpContext.RequestAborted);
        if (brigades.IsUnauthorized)
        {
            return Challenge();
        }

        Brigades = brigades.Data ?? [];

        var actIds = Input.Violations
            .Where(v => v.ActItemId is Guid id && id != Guid.Empty && !v.IsManual)
            .Select(v => v.ActItemId!.Value)
            .Distinct()
            .ToList();
        if (actIds.Count > 0)
        {
            var acts = await api.GetAsync<StoppageActItemsList>(
                "api/brigade-rating/act-items?ids=" + string.Join(",", actIds),
                HttpContext.RequestAborted);
            ActItems = acts.Data?.Items ?? [];
        }

        Input.Violations ??= [];
        // На новом визите одна пустая строка для удобства; при редактировании без нарушений список пустой.
        if (!IsEdit && Input.Violations.Count == 0)
        {
            Input.Violations.Add(new ViolationFormRow());
        }

        return Page();
    }

    private static VisitFormInput FromDetail(SupervisorVisitDetail d) =>
        new()
        {
            BrigadeUserId = d.BrigadeUserId,
            WellNumber = d.WellNumber,
            OilField = d.OilField,
            Workshop = d.Workshop,
            Enterprise = d.Enterprise,
            RepairCode = d.RepairCode,
            WorkType = d.WorkType,
            WorkDuringVisit = d.WorkDuringVisit,
            VisitDate = d.VisitDate,
            StartedAtText = d.StartedAt?.ToString("HH:mm"),
            EndedAtText = d.EndedAt?.ToString("HH:mm"),
            SupervisorName = d.SupervisorName,
            Violations = d.Violations.Select(v =>
            {
                var preset = MeasurePresets.FirstOrDefault(p =>
                    string.Equals(p, v.MeasuresTaken, StringComparison.OrdinalIgnoreCase));
                return new ViolationFormRow
                {
                    ActItemId = v.ActItemId,
                    ViolationTypeText = v.ViolationTypeText,
                    IsManual = v.IsManual,
                    Description = v.Description,
                    MeasuresTakenPreset = preset ?? (string.IsNullOrWhiteSpace(v.MeasuresTaken) ? "" : "__other__"),
                    MeasuresTakenOther = preset is null ? v.MeasuresTaken : null,
                    StopHours = v.StopHours,
                    PenaltyHours = v.PenaltyHours,
                    FixProposal = v.FixProposal,
                    Note = v.Note
                };
            }).ToList()
        };

    private static string? Clean(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>Пустая строка формы — не нарушение; визит без пунктов допустим.</summary>
    private static bool IsEmptyViolation(SaveSupervisorViolationRequest v) =>
        v.ActItemId is null
        && string.IsNullOrWhiteSpace(v.ViolationTypeText)
        && string.IsNullOrWhiteSpace(v.Description)
        && string.IsNullOrWhiteSpace(v.MeasuresTaken)
        && v.StopHours == 0
        && v.PenaltyHours == 0
        && string.IsNullOrWhiteSpace(v.FixProposal)
        && string.IsNullOrWhiteSpace(v.Note);

    public sealed class VisitFormInput
    {
        public Guid BrigadeUserId { get; set; }
        public string? WellNumber { get; set; }
        public string? OilField { get; set; }
        public string? Workshop { get; set; }
        public string? Enterprise { get; set; }
        public string? RepairCode { get; set; }
        public string? WorkType { get; set; }
        public string? WorkDuringVisit { get; set; }
        public DateOnly VisitDate { get; set; }
        public string? StartedAtText { get; set; }
        public string? EndedAtText { get; set; }
        public string? SupervisorName { get; set; }
        public List<ViolationFormRow> Violations { get; set; } = [];
    }

    public sealed class ViolationFormRow
    {
        public Guid? ActItemId { get; set; }
        public string? ViolationTypeText { get; set; }
        public bool IsManual { get; set; } = true;
        public string? Description { get; set; }
        public string? MeasuresTakenPreset { get; set; }
        public string? MeasuresTakenOther { get; set; }
        public decimal StopHours { get; set; }
        public decimal PenaltyHours { get; set; }
        public string? FixProposal { get; set; }
        public string? Note { get; set; }
    }
}
