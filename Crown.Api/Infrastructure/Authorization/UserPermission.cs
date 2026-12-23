using Microsoft.AspNetCore.Identity;
using Crown.Infrastructure.Identity;

namespace Crown.Infrastructure.Authorization;

/// <summary>Флаги матрицы прав на API, не только в Razor.</summary>
public static class UserPermission
{
    public static bool IsStaff(System.Security.Claims.ClaimsPrincipal user) =>
        user.IsInRole(AppRoles.Administrator) || user.IsInRole(AppRoles.Dispatcher);

    public static async Task<bool> CanViewWarehouseAsync(
        System.Security.Claims.ClaimsPrincipal principal,
        UserManager<ApplicationUser> users)
    {
        if (IsStaff(principal))
        {
            return true;
        }

        var user = await users.GetUserAsync(principal);
        return user is { IsActive: true, CanViewWarehouse: true };
    }

    public static async Task<bool> CanViewTransportAsync(
        System.Security.Claims.ClaimsPrincipal principal,
        UserManager<ApplicationUser> users)
    {
        if (IsStaff(principal))
        {
            return true;
        }

        var user = await users.GetUserAsync(principal);
        return user is { IsActive: true, CanViewTransport: true };
    }

    /// <summary>Каталог оборудования: staff, флаг управления или подразделение-исполнитель заявки.</summary>
    public static async Task<bool> CanReadEquipmentCatalogAsync(
        System.Security.Claims.ClaimsPrincipal principal,
        UserManager<ApplicationUser> users)
    {
        if (IsStaff(principal) || principal.IsInRole(AppRoles.Department))
        {
            return true;
        }

        var user = await users.GetUserAsync(principal);
        return user is { IsActive: true, CanManageEquipment: true };
    }

    /// <summary>Список единиц спецтехники: staff, флаг просмотра или подразделение (назначение на заявку).</summary>
    public static async Task<bool> CanReadSpecialVehiclesAsync(
        System.Security.Claims.ClaimsPrincipal principal,
        UserManager<ApplicationUser> users)
    {
        if (IsStaff(principal) || principal.IsInRole(AppRoles.Department))
        {
            return true;
        }

        var user = await users.GetUserAsync(principal);
        return user is { IsActive: true, CanViewSpecialVehicles: true };
    }
}
