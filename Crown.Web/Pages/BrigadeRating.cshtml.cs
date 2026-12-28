using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize]
public sealed class BrigadeRatingModel(CrownApiClient api, AppTime time) : PageModel
{
    /// <summary>Своя бригада — зелёным; остальные — спокойный цвет по цеху.</summary>
    public string BrigadeColor(Guid id, Guid myId, string? workshop, List<string> workshopOrder)
    {
        if (id != Guid.Empty && id == myId)
        {
            return " brigade-own";
        }

        var i = workshopOrder.FindIndex(w => string.Equals(w, (workshop ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase));
        return i < 0 ? string.Empty : " brigade-ws-" + (i % 8);
    }

    public static string? BrigadeTitle(string? workshop) =>
        string.IsNullOrWhiteSpace(workshop) ? null : "Цех " + workshop.Trim();

    private bool CanAccess =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanViewBrigadeRatingClaim)?.Value == "1"
        || User.FindFirst(CrownAuthHandler.CanOperateBrigadeRatingClaim)?.Value == "1";

    /// <summary>Ввод остановок — staff или оператор рейтинга.</summary>
    public bool CanEnter =>
        User.IsInRole(AppRoles.Administrator)
        || User.IsInRole(AppRoles.Dispatcher)
        || User.FindFirst(CrownAuthHandler.CanOperateBrigadeRatingClaim)?.Value == "1";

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

    /// <summary>hours — часы простоя (Score), claims — число нарушений. Худшая бригада внизу.</summary>
    [BindProperty(SupportsGet = true)]
    public string Sort { get; set; } = "hours";

    public BrigadeRatingDashboard? Dashboard { get; private set; }

    public string? Error { get; private set; }

    /// <summary>От года самой старой остановки до «сегодня» (AppTimeZone).</summary>
    public IReadOnlyList<int> AvailableYears { get; private set; } = [];

    /// <summary>
    /// Переключатель пресетов: «Месяц» всегда текущий (без year/month из предыдущего вида),
    /// иначе после «Год» уезжает январь (PeriodStart.Month == 1).
    /// </summary>
    public string PeriodUrl(string period) =>
        UiHelpers.BuildUrl(
            "/brigade-rating",
            ("period", period),
            ("year", period == "year" ? Year?.ToString() : null),
            ("sort", Sort == "claims" ? "claims" : null));

    public async Task<IActionResult> OnGetAsync()
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        var period = NormalizePeriod(Period);
        Period = period;
        Sort = NormalizeSort(Sort);
        var today = time.GetToday();

        var url = UiHelpers.BuildUrl(
            "api/brigade-rating/dashboard",
            ("period", period == "custom" ? null : period),
            ("from", period == "custom" ? From?.ToString("yyyy-MM-dd") : null),
            ("to", period == "custom" ? To?.ToString("yyyy-MM-dd") : null),
            ("year", period is "month" or "year" ? Year?.ToString() : null),
            ("month", period == "month" ? Month?.ToString() : null));

        // custom без дат — API возьмёт текущий месяц; иначе явный from/to.
        if (period == "custom" && From is null && To is null)
        {
            url = UiHelpers.BuildUrl("api/brigade-rating/dashboard", ("period", "month"));
            Period = "month";
        }

        var result = await api.GetAsync<BrigadeRatingDashboard>(url, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error ?? "Не удалось загрузить рейтинг бригад.";
            AvailableYears = [today.Year];
            return Page();
        }

        Dashboard = result.Data;
        Period = Dashboard.Period;
        Sort = NormalizeSort(Sort);
        From = Dashboard.PeriodStart;
        To = Dashboard.PeriodEnd;
        Year = Dashboard.PeriodStart.Year;
        Month = Dashboard.PeriodStart.Month;
        AvailableYears = BuildYears(Dashboard.EarliestYear, today.Year);
        return Page();
    }

    public async Task<IActionResult> OnGetExportAsync(
        string? period,
        DateOnly? from,
        DateOnly? to,
        int? year,
        int? month)
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        var key = NormalizePeriod(period);
        var today = time.GetToday();
        var url = key == "custom"
            ? UiHelpers.BuildUrl(
                "api/brigade-rating/export.xlsx",
                ("from", from?.ToString("yyyy-MM-dd")),
                ("to", to?.ToString("yyyy-MM-dd")))
            : UiHelpers.BuildUrl(
                "api/brigade-rating/export.xlsx",
                ("from", ResolveExportFrom(key, year, month, today)?.ToString("yyyy-MM-dd")),
                ("to", ResolveExportTo(key, year, month, today)?.ToString("yyyy-MM-dd")));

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
            ?? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? "Анализ Остановок.xlsx";
        return File(stream, contentType, fileName);
    }

    /// <summary>JSON для модалки топа: связанные остановки/проверки.</summary>
    public async Task<IActionResult> OnGetTopDetailsAsync(
        string kind,
        string key,
        string? period,
        DateOnly? from,
        DateOnly? to,
        int? year,
        int? month)
    {
        if (!CanAccess)
        {
            return Forbid();
        }

        var periodKey = NormalizePeriod(period ?? Period);
        var url = UiHelpers.BuildUrl(
            "api/brigade-rating/dashboard/top-details",
            ("kind", kind),
            ("key", key),
            ("period", periodKey == "custom" ? null : periodKey),
            ("from", periodKey == "custom" ? from?.ToString("yyyy-MM-dd") : null),
            ("to", periodKey == "custom" ? to?.ToString("yyyy-MM-dd") : null),
            ("year", periodKey is "month" or "year" ? year?.ToString() : null),
            ("month", periodKey == "month" ? month?.ToString() : null));

        var result = await api.GetAsync<BrigadeTopDetails>(url, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return new JsonResult(new { error = result.Error ?? "load_failed" })
            {
                StatusCode = result.Status is >= 400 and < 600 ? result.Status : 502
            };
        }

        return new JsonResult(result.Data, CrownApiClient.JsonOptions);
    }

    private static string NormalizeSort(string? sort) =>
        string.Equals(sort, "claims", StringComparison.OrdinalIgnoreCase) ? "claims" : "hours";

    private static string NormalizePeriod(string? period) =>
        (period ?? "month").Trim().ToLowerInvariant() switch
        {
            "today" => "today",
            "year" => "year",
            "custom" => "custom",
            _ => "month"
        };

    private static IReadOnlyList<int> BuildYears(int earliest, int todayYear)
    {
        var from = Math.Min(earliest, todayYear);
        if (from > todayYear)
        {
            from = todayYear;
        }

        return Enumerable.Range(from, todayYear - from + 1).Reverse().ToList();
    }

    private static DateOnly? ResolveExportFrom(string period, int? year, int? month, DateOnly today)
    {
        return period switch
        {
            "today" => today,
            "year" => new DateOnly(year is >= 2000 and <= 2100 ? year.Value : today.Year, 1, 1),
            "month" => new DateOnly(
                year is >= 2000 and <= 2100 ? year.Value : today.Year,
                month is >= 1 and <= 12 ? month.Value : today.Month,
                1),
            _ => null
        };
    }

    private static DateOnly? ResolveExportTo(string period, int? year, int? month, DateOnly today)
    {
        if (period == "today")
        {
            return today;
        }

        if (period == "year")
        {
            return new DateOnly(year is >= 2000 and <= 2100 ? year.Value : today.Year, 12, 31);
        }

        if (period == "month")
        {
            var start = new DateOnly(
                year is >= 2000 and <= 2100 ? year.Value : today.Year,
                month is >= 1 and <= 12 ? month.Value : today.Month,
                1);
            var end = start.AddMonths(1).AddDays(-1);
            return end > today && start.Year == today.Year && start.Month == today.Month ? today : end;
        }

        return null;
    }
}
