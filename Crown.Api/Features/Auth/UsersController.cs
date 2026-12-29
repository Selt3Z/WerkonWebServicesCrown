using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Crown.Contracts.Auth;
using Crown.Contracts.Common;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;

namespace Crown.Features.Auth;

[ApiController]
[Route("api/users")]
[Authorize]
public sealed class UsersController : ControllerBase
{
    // Длины колонок AspNetUsers.BrigadeNumber / BrigadeWorkshop (см. AppDbContext).
    private const int BrigadeNumberMaxLength = 50;
    private const int BrigadeWorkshopMaxLength = 100;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly RoleManager<IdentityRole<Guid>> _roleManager;
    private readonly AppDbContext _db;

    public UsersController(
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole<Guid>> roleManager,
        AppDbContext db)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _db = db;
    }

    [HttpGet]
    [Authorize(Policy = AuthorizationPolicies.ManageUsers)]
    public async Task<ActionResult<PagedResponse<UserListItemResponse>>> GetAll(
        [FromQuery] int? skip,
        [FromQuery] int? take,
        [FromQuery] string? role,
        [FromQuery] string? excludeRole,
        [FromQuery] string? sort,
        [FromQuery] string? dir,
        CancellationToken cancellationToken)
    {
        var (normalizedSkip, normalizedTake) = QueryPagingExtensions.NormalizePaging(skip, take);

        var query = _userManager.Users.AsQueryable();
        // Служебный test для ПБиОТ в списках не показываем.
        query = query.Where(u => u.UserName != Crown.Infrastructure.Pbiot.PbiotAccount.UserName);
        var roleName = (role ?? string.Empty).Trim();
        if (roleName.Length > 0 && AppRoles.All.Contains(roleName))
        {
            // Роль лежит в AspNetUserRoles, на самой учётке её нет.
            query = query.Where(u => _db.UserRoles.Any(ur =>
                ur.UserId == u.Id
                && _db.Roles.Any(r => r.Id == ur.RoleId && r.Name == roleName)));
        }
        else
        {
            var excluded = (excludeRole ?? string.Empty).Trim();
            if (excluded.Length > 0 && AppRoles.All.Contains(excluded))
            {
                // Страница пользователей прячет заказчиков: они живут на отдельном списке.
                query = query.Where(u => !_db.UserRoles.Any(ur =>
                    ur.UserId == u.Id
                    && _db.Roles.Any(r => r.Id == ur.RoleId && r.Name == excluded)));
            }
        }

        var byActivity = string.Equals(sort, "activity", StringComparison.OrdinalIgnoreCase);
        var activityAsc = string.Equals(dir, "asc", StringComparison.OrdinalIgnoreCase);
        var ordered = byActivity
            ? (activityAsc
                ? query.OrderBy(x => x.LastActivityAtUtc == null).ThenBy(x => x.LastActivityAtUtc).ThenBy(x => x.UserName)
                : query.OrderBy(x => x.LastActivityAtUtc == null).ThenByDescending(x => x.LastActivityAtUtc).ThenBy(x => x.UserName))
            : query.OrderBy(x => x.UserName).ThenBy(x => x.Id);

        var users = await ordered
            .Skip(normalizedSkip)
            .Take(normalizedTake + 1)
            .ToListAsync(cancellationToken);

        var hasMore = users.Count > normalizedTake;

        if (hasMore)
        {
            users.RemoveAt(users.Count - 1);
        }

        // Роли одним JOIN — не N× GetRolesAsync.
        var userIds = users.Select(u => u.Id).ToList();
        var roleByUser = await (
                from ur in _db.UserRoles
                join r in _db.Roles on ur.RoleId equals r.Id
                where userIds.Contains(ur.UserId)
                select new { ur.UserId, r.Name })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var primaryRole = roleByUser
            .GroupBy(x => x.UserId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => x.Name).OrderBy(x => x).FirstOrDefault() ?? string.Empty);

        var items = users.Select(user =>
        {
            primaryRole.TryGetValue(user.Id, out var role);
            role ??= string.Empty;
            return MapListItem(user, role, forDisplay: true);
        }).ToList();

        return Ok(new PagedResponse<UserListItemResponse>
        {
            Items = items,
            HasMore = hasMore
        });
    }

    /// <summary>Активные подразделения для выбора получателя оповещения.</summary>
    [HttpGet("departments")]
    [Authorize(Policy = AuthorizationPolicies.ManageUsers)]
    public async Task<ActionResult<List<DepartmentOptionResponse>>> GetDepartments(
        CancellationToken cancellationToken)
    {
        var ids = await (
                from ur in _db.UserRoles
                join r in _db.Roles on ur.RoleId equals r.Id
                where r.Name == AppRoles.Department
                select ur.UserId)
            .ToListAsync(cancellationToken);

        var items = await _userManager.Users
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id) && u.IsActive)
            .OrderBy(u => u.DisplayName)
            .ThenBy(u => u.UserName)
            .Select(u => new DepartmentOptionResponse
            {
                Id = u.Id,
                DisplayName = u.DisplayName
            })
            .ToListAsync(cancellationToken);

        return Ok(items);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserListItemResponse>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var user = await _userManager.Users
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (user is null || Crown.Infrastructure.Pbiot.PbiotAccountService.IsPbiotUser(user))
        {
            return NotFound();
        }

        if (!await CanAccessUserAsync(user.Id, cancellationToken))
        {
            return Forbid();
        }

        // Настройки пользователя — сырое имя без « №…» (номер правится отдельным полем).
        return Ok(await MapListItemAsync(user, forDisplay: false));
    }

    [HttpPost]
    [Authorize(Policy = AuthorizationPolicies.ManageUsers)]
    public async Task<ActionResult<UserListItemResponse>> Create(
        SaveUserRequest request,
        CancellationToken cancellationToken)
    {
        var validationError = await ValidateRequestAsync(
            request,
            isEdit: false,
            currentRole: null,
            cancellationToken);

        if (validationError is not null)
        {
            return BadRequest(ApiErrors.FromCode(validationError));
        }

        var role = request.Role.Trim();
        var userName = LoginNormalizer.Normalize(request.UserName);
        var userId = Guid.NewGuid();
        var notifyError = await ValidateIgnoreNotifyAsync(
            request,
            role,
            userId,
            cancellationToken);
        if (notifyError is not null)
        {
            return BadRequest(ApiErrors.FromCode(notifyError));
        }

        var email = UserEmail.Normalize(request.Email);
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = userName,
            DisplayName = request.DisplayName.Trim(),
            // Номер/цех — только у роли Brigade.
            BrigadeNumber = IsBrigadeRole(role) ? NormalizeBrigadeField(request.BrigadeNumber) : null,
            BrigadeWorkshop = IsBrigadeRole(role) ? NormalizeBrigadeField(request.BrigadeWorkshop) : null,
            Email = email,
            EmailConfirmed = email is not null,
            IgnoreNotifyUserId = IsDepartmentRole(role) ? request.IgnoreNotifyUserId : null,
            IsActive = request.IsActive
        };

        var createResult = await _userManager.CreateAsync(user, request.Password!);

        if (!createResult.Succeeded)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(createResult.Errors));
        }

        await _userManager.AddToRoleAsync(user, role);
        if (IsBrigadeRole(role))
        {
            await CopyWorkshopAccessAsync(user, cancellationToken);
        }

        return CreatedAtAction(nameof(GetById), new { id = user.Id }, await MapListItemAsync(user));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<UserListItemResponse>> Update(
        Guid id,
        SaveUserRequest request,
        CancellationToken cancellationToken)
    {
        var user = await _userManager.Users
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (user is null || Crown.Infrastructure.Pbiot.PbiotAccountService.IsPbiotUser(user))
        {
            return NotFound();
        }

        if (!await CanAccessUserAsync(user.Id, cancellationToken))
        {
            return Forbid();
        }

        var isSelfProfileEdit = await IsSelfProfileEditAsync(user.Id, cancellationToken);

        if (isSelfProfileEdit)
        {
            return await UpdateSelfProfileAsync(user, request, cancellationToken);
        }

        var currentRoles = await _userManager.GetRolesAsync(user);
        var currentRole = currentRoles.OrderBy(x => x).FirstOrDefault() ?? string.Empty;
        var isProtectedAdmin = IsProtectedAdminUser(user);

        var validationError = await ValidateRequestAsync(
            request,
            isEdit: true,
            currentRole,
            cancellationToken);

        if (validationError is not null)
        {
            return BadRequest(ApiErrors.FromCode(validationError));
        }

        if (isProtectedAdmin)
        {
            if (!string.Equals(user.UserName, LoginNormalizer.Normalize(request.UserName), StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(ApiErrors.FromCode(ApiErrorCodes.ProtectedAdminLoginImmutable));
            }

            if (!string.Equals(currentRole, request.Role.Trim(), StringComparison.Ordinal))
            {
                return BadRequest(ApiErrors.FromCode(ApiErrorCodes.ProtectedAdminRoleImmutable));
            }
        }

        var newRole = request.Role.Trim();
        var notifyError = await ValidateIgnoreNotifyAsync(
            request,
            newRole,
            user.Id,
            cancellationToken);
        if (notifyError is not null)
        {
            return BadRequest(ApiErrors.FromCode(notifyError));
        }

        var roleChanged = !string.Equals(currentRole, newRole, StringComparison.Ordinal);

        // Смена роли разрешена только внутри тройки Department/Customer/Brigade (и с обеих сторон).
        // Проверяем ДО любых изменений, чтобы не сохранить профиль при отказе по роли.
        if (roleChanged
            && (!AppRoles.IsSwitchableRole(currentRole) || !AppRoles.IsSwitchableRole(newRole)))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.RoleImmutable));
        }

        var currentUser = await _userManager.GetUserAsync(User);

        if (!request.IsActive && currentUser is not null && currentUser.Id == user.Id)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CannotDeactivateOwnAccount));
        }

        var wasBrigadeRole = IsBrigadeRole(currentRole);
        var oldWorkshop = user.BrigadeWorkshop;
        user.DisplayName = request.DisplayName.Trim();
        // При уходе с Brigade номер/цех очищаются; при входе берутся из запроса.
        user.BrigadeNumber = IsBrigadeRole(newRole) ? NormalizeBrigadeField(request.BrigadeNumber) : null;
        user.BrigadeWorkshop = IsBrigadeRole(newRole) ? NormalizeBrigadeField(request.BrigadeWorkshop) : null;
        // Получатель оповещения — только у подразделения.
        user.IgnoreNotifyUserId = IsDepartmentRole(newRole) ? request.IgnoreNotifyUserId : null;
        ApplyEmail(user, request.Email);
        // Seed admin нельзя деактивировать из UI/API — иначе потеряем вход в систему.
        var wasActive = user.IsActive;
        user.IsActive = isProtectedAdmin || request.IsActive;

        var newUserName = LoginNormalizer.Normalize(request.UserName);
        if (!isProtectedAdmin
            && !string.Equals(user.UserName, newUserName, StringComparison.Ordinal))
        {
            var setUserNameResult = await _userManager.SetUserNameAsync(user, newUserName);

            if (!setUserNameResult.Succeeded)
            {
                return BadRequest(ApiErrors.FromIdentityErrors(setUserNameResult.Errors));
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            // Свой пароль — только через CurrentPassword; чужой (admin) — reset без текущего.
            var isSelfPasswordChange = currentUser is not null && currentUser.Id == user.Id;
            var passwordError = await ApplyPasswordChangeAsync(user, request, isSelfPasswordChange);
            if (passwordError is not null)
            {
                return passwordError;
            }
        }

        var updateResult = await _userManager.UpdateAsync(user);

        if (!updateResult.Succeeded)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(updateResult.Errors));
        }

        // Переключение роли внутри Department/Customer/Brigade (проверено выше).
        // Protected admin сюда не попадает: его роль сверена на ProtectedAdminRoleImmutable.
        if (roleChanged)
        {
            if (!string.IsNullOrEmpty(currentRole))
            {
                var removeResult = await _userManager.RemoveFromRoleAsync(user, currentRole);
                if (!removeResult.Succeeded)
                {
                    return BadRequest(ApiErrors.FromIdentityErrors(removeResult.Errors));
                }
            }

            var addResult = await _userManager.AddToRoleAsync(user, newRole);
            if (!addResult.Succeeded)
            {
                return BadRequest(ApiErrors.FromIdentityErrors(addResult.Errors));
            }
        }

        // Смена роли/деактивация — сбросить stamp, cookie перестанет проходить validation.
        if (roleChanged || wasActive != user.IsActive)
        {
            await _userManager.UpdateSecurityStampAsync(user);
        }

        // Стал бригадой или перешёл в другой цех — права как у нового цеха.
        if (IsBrigadeRole(newRole)
            && (!wasBrigadeRole || !string.Equals(oldWorkshop, user.BrigadeWorkshop, StringComparison.OrdinalIgnoreCase)))
        {
            await CopyWorkshopAccessAsync(user, cancellationToken);
        }

        return Ok(await MapListItemAsync(user));
    }

    /// <summary>
    /// Права цеха хранятся у самих бригад. Новая (или переведённая) бригада получает флаг,
    /// только если он есть у всех остальных бригад цеха; каталог документации — если доступ
    /// к нему есть у каждой бригады цеха.
    /// </summary>
    private async Task CopyWorkshopAccessAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        var workshop = user.BrigadeWorkshop?.Trim();
        if (string.IsNullOrEmpty(workshop))
        {
            return;
        }

        var brigadeIds = (await _userManager.GetUsersInRoleAsync(AppRoles.Brigade)).Select(x => x.Id).ToHashSet();
        // Цех сравниваем без учёта регистра и пробелов — в памяти, бригад немного.
        var withWorkshop = await _userManager.Users.AsNoTracking()
            .Where(x => x.Id != user.Id && x.BrigadeWorkshop != null)
            .ToListAsync(cancellationToken);
        var peers = withWorkshop
            .Where(x => brigadeIds.Contains(x.Id)
                        && string.Equals(x.BrigadeWorkshop!.Trim(), workshop, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (peers.Count == 0)
        {
            return;
        }

        user.CanBeExecutor = peers.All(x => x.CanBeExecutor);
        user.CanCreateTransportRequests = peers.All(x => x.CanCreateTransportRequests);
        user.CanManageEquipment = peers.All(x => x.CanManageEquipment);
        user.CanViewTransport = peers.All(x => x.CanViewTransport);
        user.CanViewSpecialVehicles = peers.All(x => x.CanViewSpecialVehicles);
        user.CanViewWarehouse = peers.All(x => x.CanViewWarehouse);
        user.CanViewSummary = peers.All(x => x.CanViewSummary);
        user.CanViewAllRequests = peers.All(x => x.CanViewAllRequests);
        user.CanManageAllPersonnel = peers.All(x => x.CanManageAllPersonnel);
        user.CanFillTimesheet = peers.All(x => x.CanFillTimesheet);
        user.CanManageTimesheets = peers.All(x => x.CanManageTimesheets);
        user.CanViewBrigadeRating = peers.All(x => x.CanViewBrigadeRating);
        user.CanOperateBrigadeRating = peers.All(x => x.CanOperateBrigadeRating);
        user.DocumentationEnabled = peers.All(x => x.DocumentationEnabled);
        await _userManager.UpdateAsync(user);

        var peerIds = peers.Select(x => x.Id).ToList();
        var peerMembers = await _db.DocumentationLibraryMembers.AsNoTracking()
            .Where(x => peerIds.Contains(x.UserId))
            .ToListAsync(cancellationToken);
        var own = await _db.DocumentationLibraryMembers
            .Where(x => x.UserId == user.Id)
            .Select(x => x.LibraryId)
            .ToListAsync(cancellationToken);
        foreach (var group in peerMembers.GroupBy(x => x.LibraryId))
        {
            if (group.Select(x => x.UserId).Distinct().Count() == peerIds.Count && !own.Contains(group.Key))
            {
                _db.DocumentationLibraryMembers.Add(new Crown.Domain.Entities.DocumentationLibraryMember
                {
                    Id = Guid.NewGuid(),
                    LibraryId = group.Key,
                    UserId = user.Id,
                    CanWrite = group.All(x => x.CanWrite),
                    CreatedAt = DateTimeOffset.UtcNow
                });
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthorizationPolicies.ManageUsers)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var user = await _userManager.Users
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (user is null || Crown.Infrastructure.Pbiot.PbiotAccountService.IsPbiotUser(user))
        {
            return NotFound();
        }

        var currentUser = await _userManager.GetUserAsync(User);

        if (currentUser is not null && currentUser.Id == user.Id)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CannotDeleteOwnAccount));
        }

        if (IsProtectedAdminUser(user))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.ProtectedAdminCannotDelete));
        }

        // Снимок ФИО в заявках до SetNull по FK (имя остаётся текстом, у бригады — с номером).
        var snapshotName = UserDisplay.Format(user);
        await _db.ServiceRequests
            .IgnoreQueryFilters()
            .Where(x => x.InitiatorUserId == user.Id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.InitiatorName, snapshotName),
                cancellationToken);
        await _db.ServiceRequests
            .IgnoreQueryFilters()
            .Where(x => x.ExecutorUserId == user.Id)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.ExecutorName, snapshotName),
                cancellationToken);

        var deleteResult = await _userManager.DeleteAsync(user);

        if (!deleteResult.Succeeded)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(deleteResult.Errors));
        }

        return NoContent();
    }

    private async Task<bool> CanAccessUserAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (User.IsInRole(AppRoles.Administrator))
        {
            return true;
        }

        // Dispatcher / Department — только свой профиль
        if (!User.IsInRole(AppRoles.Dispatcher) && !User.IsInRole(AppRoles.Department))
        {
            return false;
        }

        var currentUser = await _userManager.GetUserAsync(User);
        return currentUser is not null && currentUser.Id == userId;
    }

    private async Task<bool> IsSelfProfileEditAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (User.IsInRole(AppRoles.Administrator))
        {
            return false;
        }

        var currentUser = await _userManager.GetUserAsync(User);
        return currentUser is not null && currentUser.Id == userId;
    }

    private async Task<ActionResult<UserListItemResponse>> UpdateSelfProfileAsync(
        ApplicationUser user,
        SaveUserRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.DisplayNameRequired));
        }

        user.DisplayName = request.DisplayName.Trim();
        var emailError = ValidateEmail(request.Email);
        if (emailError is not null)
        {
            return BadRequest(ApiErrors.FromCode(emailError));
        }

        ApplyEmail(user, request.Email);

        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            var passwordError = await ApplyPasswordChangeAsync(user, request, isSelfPasswordChange: true);
            if (passwordError is not null)
            {
                return passwordError;
            }
        }

        var updateResult = await _userManager.UpdateAsync(user);

        if (!updateResult.Succeeded)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(updateResult.Errors));
        }

        return Ok(await MapListItemAsync(user));
    }

    private async Task<ActionResult?> ApplyPasswordChangeAsync(
        ApplicationUser user,
        SaveUserRequest request,
        bool isSelfPasswordChange)
    {
        if (isSelfPasswordChange)
        {
            if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            {
                return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CurrentPasswordRequired));
            }

            var changeResult = await _userManager.ChangePasswordAsync(
                user,
                request.CurrentPassword,
                request.Password!);

            if (!changeResult.Succeeded)
            {
                // Неверный текущий пароль — отдельный код; остальные ошибки Identity как есть.
                if (changeResult.Errors.Any(e =>
                        string.Equals(e.Code, "PasswordMismatch", StringComparison.OrdinalIgnoreCase)))
                {
                    return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CurrentPasswordInvalid));
                }

                return BadRequest(ApiErrors.FromIdentityErrors(changeResult.Errors));
            }

            return null;
        }

        var token = await _userManager.GeneratePasswordResetTokenAsync(user);
        var passwordResult = await _userManager.ResetPasswordAsync(user, token, request.Password!);

        if (!passwordResult.Succeeded)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(passwordResult.Errors));
        }

        return null;
    }

    private async Task<string?> ValidateRequestAsync(
        SaveUserRequest request,
        bool isEdit,
        string? currentRole,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.UserName))
        {
            return ApiErrorCodes.UserNameRequired;
        }

        if (string.Equals(
                LoginNormalizer.Normalize(request.UserName),
                Crown.Infrastructure.Pbiot.PbiotAccount.UserName,
                StringComparison.OrdinalIgnoreCase))
        {
            return ApiErrorCodes.PbiotAccountProtected;
        }

        if (string.IsNullOrWhiteSpace(request.DisplayName))
        {
            return ApiErrorCodes.DisplayNameRequired;
        }

        if (string.IsNullOrWhiteSpace(request.Role) || !AppRoles.All.Contains(request.Role))
        {
            return ApiErrorCodes.RoleRequired;
        }

        if (!isEdit && string.IsNullOrWhiteSpace(request.Password))
        {
            return ApiErrorCodes.PasswordRequired;
        }

        if (!await _roleManager.RoleExistsAsync(request.Role))
        {
            return ApiErrorCodes.RoleNotFound;
        }

        var emailError = ValidateEmail(request.Email);
        if (emailError is not null)
        {
            return emailError;
        }

        // Для роли Brigade номер и цех обязательны (и ограничены длиной колонок).
        if (IsBrigadeRole(request.Role.Trim()))
        {
            var number = NormalizeBrigadeField(request.BrigadeNumber);
            var workshop = NormalizeBrigadeField(request.BrigadeWorkshop);

            if (number is null)
            {
                return ApiErrorCodes.BrigadeNumberRequired;
            }

            if (workshop is null)
            {
                return ApiErrorCodes.BrigadeWorkshopRequired;
            }

            if (number.Length > BrigadeNumberMaxLength)
            {
                return ApiErrorCodes.BrigadeNumberTooLong;
            }

            if (workshop.Length > BrigadeWorkshopMaxLength)
            {
                return ApiErrorCodes.BrigadeWorkshopTooLong;
            }
        }

        return null;
    }

    /// <param name="forDisplay">
    /// true — в списках: у бригады имя + « №…»; false — форма редактирования (сырое DisplayName).
    /// </param>
    private async Task<UserListItemResponse> MapListItemAsync(ApplicationUser user, bool forDisplay = true)
    {
        var roles = await _userManager.GetRolesAsync(user);
        var role = roles.OrderBy(x => x).FirstOrDefault() ?? string.Empty;
        return MapListItem(user, role, forDisplay);
    }

    private static UserListItemResponse MapListItem(ApplicationUser user, string role, bool forDisplay)
    {
        var isBrigade = IsBrigadeRole(role);
        return new UserListItemResponse
        {
            Id = user.Id,
            UserName = user.UserName ?? string.Empty,
            DisplayName = forDisplay
                ? UserDisplay.FormatUserDisplay(user, isBrigade)
                : (user.DisplayName ?? string.Empty),
            BrigadeNumber = user.BrigadeNumber,
            BrigadeWorkshop = user.BrigadeWorkshop,
            Role = role,
            IsActive = user.IsActive,
            Email = UserEmail.ForResponse(user.Email),
            IgnoreNotifyUserId = IsDepartmentRole(role) ? user.IgnoreNotifyUserId : null,
            LastActivityAtUtc = user.LastActivityAtUtc
        };
    }

    private static bool IsBrigadeRole(string? role) =>
        string.Equals(role, AppRoles.Brigade, StringComparison.Ordinal);

    private static bool IsDepartmentRole(string? role) =>
        string.Equals(role, AppRoles.Department, StringComparison.Ordinal);

    private static string? ValidateEmail(string? email)
    {
        var normalized = UserEmail.Normalize(email);
        if (normalized is null)
        {
            return null;
        }

        return UserEmail.IsValid(normalized) ? null : ApiErrorCodes.EmailInvalid;
    }

    private static void ApplyEmail(ApplicationUser user, string? email)
    {
        var normalized = UserEmail.Normalize(email);
        user.Email = normalized;
        user.NormalizedEmail = normalized is null
            ? null
            : normalized.ToUpperInvariant();
        user.EmailConfirmed = normalized is not null;
    }

    /// <summary>Получатель — другое активное подразделение, не само это.</summary>
    private async Task<string?> ValidateIgnoreNotifyAsync(
        SaveUserRequest request,
        string role,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (!IsDepartmentRole(role) || request.IgnoreNotifyUserId is null)
        {
            return null;
        }

        if (request.IgnoreNotifyUserId == userId)
        {
            return ApiErrorCodes.IgnoreNotifySelf;
        }

        var target = await _userManager.Users
            .AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == request.IgnoreNotifyUserId, cancellationToken);
        if (target is null || !target.IsActive)
        {
            return ApiErrorCodes.IgnoreNotifyInvalid;
        }

        var roles = await _userManager.GetRolesAsync(target);
        return roles.Contains(AppRoles.Department) ? null : ApiErrorCodes.IgnoreNotifyInvalid;
    }

    private static string? NormalizeBrigadeField(string? value)
    {
        var trimmed = (value ?? string.Empty).Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    // Seed:AdminUserName по умолчанию "admin" — логин/роль не меняем из UI.
    private static bool IsProtectedAdminUser(ApplicationUser user) =>
        string.Equals(user.UserName, "admin", StringComparison.OrdinalIgnoreCase);
}
