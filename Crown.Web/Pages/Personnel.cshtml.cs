using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages;

[Authorize]
public sealed class PersonnelModel(CrownApiClient api) : PageModel
{
    [BindProperty(SupportsGet = true)]
    public string? Q { get; set; }

    [BindProperty(SupportsGet = true)]
    public string? State { get; set; }

    /// <summary>Для staff и права «Персонал всех» — чей персонал смотрим. Иначе всегда свой.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? OwnerUserId { get; set; }

    public List<PersonnelPerson> Items { get; private set; } = [];

    public List<RequestAssignee> Owners { get; private set; } = [];

    public bool HasMore { get; private set; }

    public string? Error { get; private set; }

    public bool IsStaff =>
        User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);

    /// <summary>Видит и правит персонал любого подразделения.</summary>
    public bool CanManageAll =>
        IsStaff || User.FindFirst(CrownAuthHandler.CanManageAllPersonnelClaim)?.Value == "1";

    public bool CanEdit => !CanManageAll || OwnerUserId is Guid;

    public async Task<IActionResult> OnGetAsync()
    {
        if (CanManageAll)
        {
            await LoadOwnersAsync();
        }
        else
        {
            OwnerUserId = null; // API возьмёт текущего
        }

        var (items, hasMore, error, challenge) = await LoadAsync(0);
        if (challenge)
        {
            return Challenge();
        }

        Items = items;
        HasMore = hasMore;
        Error = error;
        return Page();
    }

    public async Task<IActionResult> OnGetMoreAsync(int skip)
    {
        if (skip < 0)
        {
            skip = 0;
        }

        var (items, hasMore, _, challenge) = await LoadAsync(skip);
        if (challenge)
        {
            return Challenge();
        }

        Response.Headers["X-Has-More"] = hasMore ? "true" : "false";
        ViewData["ShowPersonnelOwner"] = CanManageAll && OwnerUserId is null;
        ViewData["PersonnelFromAll"] = CanManageAll && OwnerUserId is null;
        return Partial("_PersonnelRows", items);
    }

    public async Task<IActionResult> OnGetMoreCardsAsync(int skip)
    {
        if (skip < 0)
        {
            skip = 0;
        }

        var (items, hasMore, _, challenge) = await LoadAsync(skip);
        if (challenge)
        {
            return Challenge();
        }

        Response.Headers["X-Has-More"] = hasMore ? "true" : "false";
        ViewData["ShowPersonnelOwner"] = CanManageAll && OwnerUserId is null;
        ViewData["PersonnelFromAll"] = CanManageAll && OwnerUserId is null;
        return Partial("_PersonnelCards", items);
    }

    private string? EffectiveOwnerQuery() =>
        CanManageAll ? OwnerUserId?.ToString() : null;

    private async Task LoadOwnersAsync()
    {
        var result = await api.GetAsync<List<RequestAssignee>>("api/personnel/owners", HttpContext.RequestAborted);
        if (result.Ok && result.Data is not null)
        {
            Owners = result.Data;
        }
    }

    private async Task<(List<PersonnelPerson> Items, bool HasMore, string? Error, bool Challenge)> LoadAsync(int skip)
    {
        var url = UiHelpers.BuildUrl(
            "api/personnel",
            ("ownerUserId", EffectiveOwnerQuery()),
            ("search", Q?.Trim()),
            ("activeFilter", State),
            ("skip", skip.ToString()),
            ("take", UiHelpers.PageSize.ToString()));

        var result = await api.GetAsync<PagedResponse<PersonnelPerson>>(url, HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return ([], false, null, true);
        }

        if (!result.Ok || result.Data is null)
        {
            return ([], false, result.Error, false);
        }

        return (result.Data.Items, result.Data.HasMore, null, false);
    }
}
