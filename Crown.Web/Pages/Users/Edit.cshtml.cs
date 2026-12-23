using System.Security.Claims;
using Crown.Web.Models;
using Crown.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Crown.Web.Pages.Users;

[Authorize(Roles = AppRoles.Administrator)]
public sealed class UserEditModel(CrownApiClient api) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new() { Role = AppRoles.Department, IsActive = true };

    public Guid? UserId { get; private set; }

    /// <summary>Пришли со страницы заказчиков: создание или правка роли Заказчик.</summary>
    [BindProperty(SupportsGet = true)]
    public bool Customer { get; set; }

    public bool IsNew => UserId is null;

    public bool CustomerContext => Customer || Input.Role == AppRoles.Customer;

    public string ListUrl => CustomerContext ? "/users/customers" : "/users";

    /// <summary>При смене собственного пароля API требует текущий.</summary>
    public bool IsSelf =>
        UserId is not null && User.FindFirstValue(ClaimTypes.NameIdentifier) == UserId.ToString();

    /// <summary>Seed-аккаунт admin: логин и роль только через конфиг/БД.</summary>
    public bool IsProtectedAdmin { get; private set; }

    public DateTime? LastActivityAtUtc { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Редактирование: роль можно менять только внутри Подразделение/Заказчик/Бригада.</summary>
    public bool CanSwitchRole =>
        !IsNew && !IsProtectedAdmin && !IsSelf && AppRoles.IsSwitchable(Input.Role);

    public sealed class InputModel
    {
        public string? UserName { get; set; }
        public string? DisplayName { get; set; }
        public string? BrigadeNumber { get; set; }
        public string? BrigadeWorkshop { get; set; }
        public string? Role { get; set; }
        public bool IsActive { get; set; }
        public string? Email { get; set; }
        public Guid? IgnoreNotifyUserId { get; set; }
        public string? Password { get; set; }
        public string? ConfirmPassword { get; set; }
        public string? CurrentPassword { get; set; }
    }

    public List<DepartmentOption> Departments { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid? id)
    {
        UserId = id;
        await LoadDepartmentsAsync();
        // Ссылка со страницы заказчиков: ?customer=1, стандартный bool биндер такое не берёт.
        if (!Customer && Request.Query.TryGetValue("customer", out var customerFlag)
            && (customerFlag == "1" || string.Equals(customerFlag, "true", StringComparison.OrdinalIgnoreCase)))
        {
            Customer = true;
        }

        if (id is null)
        {
            if (Customer)
            {
                Input.Role = AppRoles.Customer;
            }

            return Page();
        }

        var result = await api.GetAsync<UserListItem>($"api/users/{id}", HttpContext.RequestAborted);
        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (result.Status == 404)
        {
            return NotFound();
        }

        if (!result.Ok || result.Data is null)
        {
            Error = result.Error;
            return Page();
        }

        ApplyUser(result.Data);
        Customer = result.Data.Role == AppRoles.Customer;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(Guid? id)
    {
        UserId = id;
        await LoadDepartmentsAsync();
        IsProtectedAdmin = !IsNew
            && string.Equals(Input.UserName, "admin", StringComparison.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(Input.UserName)
            || string.IsNullOrWhiteSpace(Input.DisplayName)
            || string.IsNullOrWhiteSpace(Input.Role))
        {
            Error = "Заполните логин, имя и роль.";
            return Page();
        }

        if (IsNew && string.IsNullOrWhiteSpace(Input.Password))
        {
            Error = "Для нового пользователя нужен пароль.";
            return Page();
        }

        if (!string.IsNullOrWhiteSpace(Input.Password) || IsNew)
        {
            if (string.IsNullOrWhiteSpace(Input.ConfirmPassword))
            {
                Error = "Подтвердите пароль.";
                return Page();
            }

            if (!string.Equals(Input.Password, Input.ConfirmPassword, StringComparison.Ordinal))
            {
                Error = "Пароль и подтверждение не совпадают.";
                return Page();
            }

            if (IsSelf && string.IsNullOrWhiteSpace(Input.CurrentPassword))
            {
                Error = "Укажите текущий пароль.";
                return Page();
            }
        }

        // Для роли Бригада номер и цех обязательны (дублирует серверную проверку — быстрее фидбэк).
        if (Input.Role == AppRoles.Brigade)
        {
            if (string.IsNullOrWhiteSpace(Input.BrigadeNumber))
            {
                Error = "Для роли «Бригада» укажите номер бригады.";
                return Page();
            }

            if (string.IsNullOrWhiteSpace(Input.BrigadeWorkshop))
            {
                Error = "Для роли «Бригада» укажите цех.";
                return Page();
            }
        }

        var isBrigade = Input.Role == AppRoles.Brigade;
        var body = new SaveUserRequest
        {
            UserName = Input.UserName.Trim().ToLowerInvariant(),
            DisplayName = Input.DisplayName.Trim(),
            BrigadeNumber = isBrigade ? Input.BrigadeNumber?.Trim() : null,
            BrigadeWorkshop = isBrigade ? Input.BrigadeWorkshop?.Trim() : null,
            Role = Input.Role,
            // Свой профиль / seed-admin: чекбокс скрыт, IsActive уходит hidden-полем с исходным значением.
            IsActive = IsProtectedAdmin || IsSelf || Input.IsActive,
            Password = string.IsNullOrWhiteSpace(Input.Password) ? null : Input.Password,
            CurrentPassword = string.IsNullOrWhiteSpace(Input.CurrentPassword) ? null : Input.CurrentPassword,
            Email = string.IsNullOrWhiteSpace(Input.Email) ? null : Input.Email.Trim(),
            IgnoreNotifyUserId = Input.Role == AppRoles.Department ? Input.IgnoreNotifyUserId : null
        };

        var result = IsNew
            ? await api.PostAsync<UserListItem>("api/users", body, HttpContext.RequestAborted)
            : await api.PutAsync<UserListItem>($"api/users/{id}", body, HttpContext.RequestAborted);

        if (result.IsUnauthorized)
        {
            return Challenge();
        }

        if (!result.Ok)
        {
            Error = result.Error;
            return Page();
        }

        TempData["Ok"] = Input.Role == AppRoles.Customer ? "Заказчик сохранён." : "Пользователь сохранён.";
        return Redirect(Input.Role == AppRoles.Customer ? "/users/customers" : "/users");
    }

    private void ApplyUser(UserListItem user)
    {
        IsProtectedAdmin = string.Equals(user.UserName, "admin", StringComparison.OrdinalIgnoreCase);
        LastActivityAtUtc = user.LastActivityAtUtc;
        Input = new InputModel
        {
            UserName = user.UserName,
            DisplayName = user.DisplayName,
            BrigadeNumber = user.BrigadeNumber,
            BrigadeWorkshop = user.BrigadeWorkshop,
            Role = user.Role,
            IsActive = user.IsActive,
            Email = user.Email,
            IgnoreNotifyUserId = user.IgnoreNotifyUserId
        };
    }

    private async Task LoadDepartmentsAsync()
    {
        var result = await api.GetAsync<List<DepartmentOption>>("api/users/departments", HttpContext.RequestAborted);
        if (result.Ok && result.Data is not null)
        {
            Departments = result.Data;
        }
    }
}
