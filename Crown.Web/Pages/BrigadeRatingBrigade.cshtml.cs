using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Карточка бригады из рейтинга: ссылки на остановки / проверки / ППК / сводку СВ за период.</summary>
[Authorize]
public sealed class BrigadeRatingBrigadeModel(CrownApiClient api, AppTime time) : PageModel
{
    private bool CanAccess =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanViewBrigadeRatingClaim)?.Value == "1"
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

    public string BrigadeName { get; private set; } = string.Empty;

    public BrigadeRankItem? Rank { get; private set; }

    public string? Error { get; private set; }

    public string PeriodLabel { get; private set; } = string.Empty;

    public string StoppagesUrl { get; private set; } = "#";
    public string InspectionsUrl { get; private set; } = "#";
    public string PpkUrl { get; private set; } = "#";
    public string SupervisorSummaryUrl { get; private set; } = "#";
    public string BackUrl { get; private set; } = "/brigade-rating";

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

        Period = NormalizePeriod(Period);
        var today = time.GetToday();
        if (Period == "custom" && From is null && To is null)
        {
            Period = "month";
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

        string PeriodQs(string path) => UiHelpers.BuildUrl(
            path,
            ("period", Period),
            ("from", Period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
            ("to", Period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
            ("year", Period is "month" or "year" ? Year?.ToString() : null),
            ("month", Period == "month" ? Month?.ToString() : null),
            ("brigadeUserId", Id.ToString()));

        StoppagesUrl = PeriodQs("/brigade-rating/stoppages");
        InspectionsUrl = PeriodQs("/brigade-rating/inspections/supervising");
        PpkUrl = PeriodQs("/brigade-rating/ppk");
        SupervisorSummaryUrl = PeriodQs("/brigade-rating/supervisor-summary");
        BackUrl = UiHelpers.BuildUrl(
            "/brigade-rating",
            ("period", Period),
            ("from", Period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
            ("to", Period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
            ("year", Period is "month" or "year" ? Year?.ToString() : null),
            ("month", Period == "month" ? Month?.ToString() : null));

        return Page();
    }

    private static string NormalizePeriod(string? period) =>
        (period ?? "month").Trim().ToLowerInvariant() switch
        {
            "today" => "today",
            "year" => "year",
            "custom" => "custom",
            _ => "month"
        };
}
