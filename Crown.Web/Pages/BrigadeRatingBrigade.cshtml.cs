using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Карточка бригады из рейтинга: таблицы остановок / проверок / ППК / сводки СВ на этой же странице.</summary>
[Authorize]
public sealed class BrigadeRatingBrigadeModel(CrownApiClient api) : PageModel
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
    public Guid Id { get; set; }

    [BindProperty(SupportsGet = true)]
    public string Period { get; set; } = "month";

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? Year { get; set; }

    [BindProperty(SupportsGet = true)]
    public int? Month { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? Insp { get; set; }

    public string BrigadeName { get; private set; } = string.Empty;

    public BrigadeRankItem? Rank { get; private set; }

    public string? Error { get; private set; }

    public string? TableError { get; private set; }

    public string PeriodLabel { get; private set; } = string.Empty;

    public string ActiveTab { get; private set; } = string.Empty;

    public BrigadeInspectionKind InspectionKind { get; private set; } = BrigadeInspectionKind.Supervising;

    public string BackUrl { get; private set; } = "/brigade-rating";

    public string MoreUrl { get; private set; } = string.Empty;

    public bool HasMore { get; private set; }

    public List<BrigadeStoppageListItem> Stoppages { get; private set; } = [];

    public List<BrigadeInspectionListItem> Inspections { get; private set; } = [];

    public List<SupervisorVisitListItem> SupervisorVisits { get; private set; } = [];

    // Параметры периода, с которыми грузим списки (до подмены датами дашборда).
    private string listPeriod = "month";
    private DateOnly? listFrom;
    private DateOnly? listTo;
    private int? listYear;
    private int? listMonth;

    public string TabUrl(string tab, string? insp = null) => UiHelpers.BuildUrl(
        $"/brigade-rating/brigade/{Id}",
        ("period", Period),
        ("from", Period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
        ("to", Period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
        ("year", Period is "month" or "year" ? Year?.ToString() : null),
        ("month", Period == "month" ? Month?.ToString() : null),
        ("tab", tab),
        ("insp", tab == "inspections" ? insp ?? InspSlug(InspectionKind) : null));

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        if (Id == Guid.Empty)
        {
            return NotFound();
        }

        var loaded = await LoadHeaderAsync();
        if (loaded is not null)
        {
            return loaded;
        }

        ActiveTab = NormalizeTab(Tab);
        InspectionKind = NormalizeInsp(Insp);
        if (ActiveTab.Length > 0)
        {
            var challenge = await LoadTableAsync(0);
            if (challenge)
            {
                return Challenge();
            }
        }

        MoreUrl = UiHelpers.BuildUrl(
            $"/brigade-rating/brigade/{Id}",
            ("handler", "More"),
            ("period", Period),
            ("from", Period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
            ("to", Period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
            ("year", Period is "month" or "year" ? Year?.ToString() : null),
            ("month", Period == "month" ? Month?.ToString() : null),
            ("tab", ActiveTab),
            ("insp", ActiveTab == "inspections" ? InspSlug(InspectionKind) : null));

        return Page();
    }

    public async Task<IActionResult> OnGetMoreAsync(int skip)
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        if (skip < 0)
        {
            skip = 0;
        }

        ActiveTab = NormalizeTab(Tab);
        InspectionKind = NormalizeInsp(Insp);
        listPeriod = NormalizePeriod(Period);
        listFrom = From;
        listTo = To;
        listYear = Year;
        listMonth = Month;
        if (listPeriod == "custom" && listFrom is null && listTo is null)
        {
            listPeriod = "month";
        }

        var challenge = await LoadTableAsync(skip);
        if (challenge)
        {
            return Challenge();
        }

        Response.Headers["X-Has-More"] = HasMore ? "true" : "false";
        return ActiveTab switch
        {
            "stoppages" => Partial("_StoppageListRows", (CanEnter, Stoppages)),
            "inspections" => Partial("_InspectionListRows", (InspectionKind, CanEnter, Inspections)),
            "ppk" => Partial("_InspectionListRows", (BrigadeInspectionKind.Ppk, CanEnter, Inspections)),
            "supervisor" => Partial("_SupervisorSummaryListRows", (CanEnter, SupervisorVisits)),
            _ => Content(string.Empty)
        };
    }

    public async Task<IActionResult> OnGetStoppageAsync(Guid stoppageId)
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        var result = await api.GetAsync<BrigadeStoppageDetail>(
            $"api/brigade-rating/stoppages/{stoppageId}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return NotFound();
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    public async Task<IActionResult> OnPostResolveRemarkAsync(
        Guid remarkId,
        bool isResolved,
        string? period,
        DateOnly? from,
        DateOnly? to,
        int? year,
        int? month,
        string? tab,
        string? insp)
    {
        if (!CanAccess || !CanEnter)
        {
            return Forbid();
        }

        var result = await api.PatchAsync<StoppageRemarkItem>(
            $"api/brigade-rating/remarks/{remarkId}/resolved",
            new SetRemarkResolvedRequest { IsResolved = isResolved },
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            TempData["Warn"] = result.Error ?? "Не удалось обновить нарушение.";
        }

        return RedirectToPage(new { id = Id, period, from, to, year, month, tab = tab ?? "stoppages", insp });
    }

    public async Task<IActionResult> OnGetInspectionAsync(Guid inspectionId)
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        var result = await api.GetAsync<BrigadeInspectionDetail>(
            $"api/brigade-rating/inspections/{inspectionId}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return NotFound();
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    public async Task<IActionResult> OnGetVisitAsync(Guid visitId)
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        var result = await api.GetAsync<SupervisorVisitDetail>(
            $"api/brigade-rating/supervisor-summary/{visitId}",
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return NotFound();
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    public async Task<IActionResult> OnPostResolveInspectionRemarkAsync(
        Guid remarkId,
        bool isResolved,
        string? period,
        DateOnly? from,
        DateOnly? to,
        int? year,
        int? month,
        string? tab,
        string? insp)
    {
        if (!CanAccess || !CanEnter)
        {
            return Forbid();
        }

        var result = await api.PatchAsync<BrigadeInspectionRemarkItem>(
            $"api/brigade-rating/inspections/remarks/{remarkId}/resolved",
            new SetRemarkResolvedRequest { IsResolved = isResolved },
            HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            TempData["Warn"] = result.Error ?? "Не удалось обновить нарушение.";
        }

        return RedirectToPage(new { id = Id, period, from, to, year, month, tab = tab ?? "inspections", insp });
    }

    private async Task<IActionResult?> LoadHeaderAsync()
    {
        Period = NormalizePeriod(Period);
        listPeriod = Period;
        listFrom = From;
        listTo = To;
        listYear = Year;
        listMonth = Month;
        if (Period == "custom" && From is null && To is null)
        {
            Period = "month";
            listPeriod = "month";
        }

        var dashUrl = UiHelpers.BuildUrl(
            "api/brigade-rating/dashboard",
            ("period", Period == "custom" ? null : Period),
            ("from", Period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
            ("to", Period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
            ("year", Period is "month" or "year" ? Year?.ToString() : null),
            ("month", Period == "month" ? Month?.ToString() : null));

        var result = await api.GetAsync<BrigadeRatingDashboard>(dashUrl, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? "Не удалось загрузить рейтинг.";
            return Page();
        }

        var d = result.Data;
        Period = d.Period;
        From = d.PeriodStart;
        To = d.PeriodEnd;
        Year = d.PeriodStart.Year;
        Month = d.PeriodStart.Month;
        PeriodLabel = $"{d.PeriodStart:dd.MM.yyyy} — {d.PeriodEnd:dd.MM.yyyy}";

        Rank = d.BrigadeRanking.FirstOrDefault(x => x.BrigadeUserId == Id);
        BrigadeName = Rank?.BrigadeName ?? "Бригада";

        // Имя, если бригады нет в рейтинге за период (но пользователь открыл ссылку).
        if (Rank is null)
        {
            var brigades = await api.GetAsync<List<BrigadeParticipant>>(
                "api/brigade-rating/brigades",
                HttpContext.RequestAborted);
            BrigadeName = brigades.Data?.FirstOrDefault(x => x.Id == Id)?.Name ?? "Бригада";
        }

        BackUrl = UiHelpers.BuildUrl(
            "/brigade-rating",
            ("period", Period),
            ("from", Period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
            ("to", Period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
            ("year", Period is "month" or "year" ? Year?.ToString() : null),
            ("month", Period == "month" ? Month?.ToString() : null));

        return null;
    }

    private async Task<bool> LoadTableAsync(int skip)
    {
        if (ActiveTab == "stoppages")
        {
            var url = ListUrl(
                "api/brigade-rating/stoppages",
                skip,
                ("brigadeUserId", Id.ToString()));
            var result = await api.GetAsync<BrigadeStoppagesPage>(url, HttpContext.RequestAborted);
            if (result.IsUnauthorized)
            {
                return true;
            }

            if (!result.Ok || result.Data is null)
            {
                TableError = result.Error ?? "Не удалось загрузить остановки.";
                return false;
            }

            Stoppages = result.Data.Items;
            HasMore = result.Data.HasMore;
            return false;
        }

        if (ActiveTab is "inspections" or "ppk")
        {
            var kind = ActiveTab == "ppk" ? BrigadeInspectionKind.Ppk : InspectionKind;
            var url = ListUrl(
                "api/brigade-rating/inspections",
                skip,
                ("kind", kind.ToString()),
                ("brigadeUserId", Id.ToString()));
            var result = await api.GetAsync<BrigadeInspectionsPage>(url, HttpContext.RequestAborted);
            if (result.IsUnauthorized)
            {
                return true;
            }

            if (!result.Ok || result.Data is null)
            {
                TableError = result.Error ?? "Не удалось загрузить проверки.";
                return false;
            }

            Inspections = result.Data.Items;
            HasMore = result.Data.HasMore;
            return false;
        }

        if (ActiveTab == "supervisor")
        {
            var url = ListUrl(
                "api/brigade-rating/supervisor-summary",
                skip,
                ("brigadeUserId", Id.ToString()));
            var result = await api.GetAsync<SupervisorVisitsPage>(url, HttpContext.RequestAborted);
            if (result.IsUnauthorized)
            {
                return true;
            }

            if (!result.Ok || result.Data is null)
            {
                TableError = result.Error ?? "Не удалось загрузить сводку.";
                return false;
            }

            SupervisorVisits = result.Data.Items;
            HasMore = result.Data.HasMore;
        }

        return false;
    }

    private string ListUrl(string path, int skip, params (string Key, string? Value)[] extra)
    {
        var pairs = new List<(string Key, string? Value)>
        {
            ("period", listPeriod == "custom" ? null : listPeriod),
            ("from", listPeriod == "custom" ? listFrom?.ToString("yyyy-MM-dd") : null),
            ("to", listPeriod == "custom" ? listTo?.ToString("yyyy-MM-dd") : null),
            ("year", listPeriod is "month" or "year" ? listYear?.ToString() : null),
            ("month", listPeriod == "month" ? listMonth?.ToString() : null),
            ("skip", skip.ToString()),
            ("take", UiHelpers.PageSize.ToString())
        };
        pairs.AddRange(extra);
        return UiHelpers.BuildUrl(path, pairs.ToArray());
    }

    private static string NormalizeTab(string? tab) =>
        (tab ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "stoppages" => "stoppages",
            "inspections" => "inspections",
            "ppk" => "ppk",
            "supervisor" => "supervisor",
            _ => string.Empty
        };

    private static BrigadeInspectionKind NormalizeInsp(string? insp) =>
        (insp ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "pdk" => BrigadeInspectionKind.Pdk,
            "pbiot" => BrigadeInspectionKind.Pbiot,
            "okn" => BrigadeInspectionKind.Okn,
            _ => BrigadeInspectionKind.Supervising
        };

    private static string InspSlug(BrigadeInspectionKind kind) => kind switch
    {
        BrigadeInspectionKind.Pdk => "pdk",
        BrigadeInspectionKind.Pbiot => "pbiot",
        BrigadeInspectionKind.Okn => "okn",
        _ => "supervising"
    };

    private static string NormalizePeriod(string? period) =>
        (period ?? "month").Trim().ToLowerInvariant() switch
        {
            "today" => "today",
            "year" => "year",
            "custom" => "custom",
            _ => "month"
        };
}
