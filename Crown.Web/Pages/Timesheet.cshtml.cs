using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

/// <summary>Табель: смена, выходной или день в пути. Часы считаются по должности.</summary>
[Authorize]
public sealed class TimesheetModel(CrownApiClient api) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public int Year { get; set; }

    [BindProperty(SupportsGet = true)]
    public int Month { get; set; }

    /// <summary>Staff и распорядитель табеля: чей табель открыт.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? OwnerUserId { get; set; }

    public List<RequestAssignee> Owners { get; private set; } = [];

    public TimesheetMonth? Sheet { get; private set; }

    public string? Error { get; private set; }

    public bool IsStaff =>
        User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);

    public bool CanManageAll =>
        IsStaff || User.FindFirst(CrownAuthHandler.CanManageTimesheetsClaim)?.Value == "1";

    public bool CanOpenTimesheet =>
        CanManageAll || User.FindFirst(CrownAuthHandler.CanFillTimesheetClaim)?.Value == "1";

    public int DaysInMonth { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        NormalizePeriod();
        if (!CanOpenTimesheet)
        {
            return RedirectToPage("/AccessDenied");
        }

        if (CanManageAll)
        {
            await LoadOwnersAsync();
            if (OwnerUserId is null)
            {
                return Page();
            }
        }

        await LoadSheetAsync();
        return Page();
    }

    public async Task<IActionResult> OnPostSaveAsync([FromBody] SaveTimesheetRequest request)
    {
        var result = await api.PutAsync<TimesheetMonth>("api/timesheet", request, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok || result.Data is null)
        {
            return BadRequest(new { error = result.Error ?? "Не удалось сохранить табель." });
        }

        return new JsonResult(result.Data);
    }

    private async Task LoadSheetAsync()
    {
        var url = UiHelpers.BuildUrl(
            "api/timesheet",
            ("ownerUserId", CanManageAll ? OwnerUserId?.ToString() : null),
            ("year", Year.ToString()),
            ("month", Month.ToString()));
        var sheet = await api.GetAsync<TimesheetMonth>(url, HttpContext.RequestAborted);
        if (sheet.IsUnauthorized)
        {
            Error = "Нет доступа к табелю.";
            return;
        }

        if (!sheet.Ok || sheet.Data is null)
        {
            Error = sheet.Error;
            return;
        }

        Sheet = sheet.Data;
    }

    private async Task LoadOwnersAsync()
    {
        var owners = await api.GetAsync<List<RequestAssignee>>("api/personnel/owners", HttpContext.RequestAborted);
        if (owners.Ok && owners.Data is not null)
        {
            Owners = owners.Data;
        }
    }

    private void NormalizePeriod()
    {
        var today = DateTime.Today;
        if (Year is < 2000 or > 2100)
        {
            Year = today.Year;
        }

        if (Month is < 1 or > 12)
        {
            Month = today.Month;
        }

        DaysInMonth = DateTime.DaysInMonth(Year, Month);
    }
}
