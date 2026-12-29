using System.Security.Claims;
using Crown.Contracts.Common;
using Crown.Contracts.Personnel;
using Crown.Domain.Entities;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.Personnel;

/// <summary>
/// Персонал подразделений (мастера и т.п.; per-user OwnerUserId, без логина).
/// Подразделение ведёт свой список; админ/диспетчер и право «Персонал всех» — чужие.
/// </summary>
[ApiController]
[Route("api/personnel")]
[Authorize(Policy = AuthorizationPolicies.BusinessData)]
public sealed class PersonnelController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;

    public PersonnelController(AppDbContext db, UserManager<ApplicationUser> users)
    {
        _db = db;
        _users = users;
    }

    private bool IsStaff =>
        User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);

    [HttpGet]
    public async Task<ActionResult<PagedResponse<PersonnelPersonResponse>>> GetAll(
        [FromQuery] Guid? ownerUserId,
        [FromQuery] string? search,
        [FromQuery] bool activeOnly = false,
        [FromQuery] string? activeFilter = null,
        [FromQuery] int? skip = null,
        [FromQuery] int? take = null,
        CancellationToken cancellationToken = default)
    {
        var canManageAll = await CanManageAllPersonnelAsync();
        if (!TryResolveOwnerScope(ownerUserId, canManageAll, out var scopeOwnerId, out var error))
        {
            return BadRequest(new { error = "owner_required", message = error });
        }

        // Без выбранного подразделения весь персонал видят staff и право «Персонал всех».
        var query = _db.PersonnelPeople.AsNoTracking();
        if (scopeOwnerId is Guid ownerId)
        {
            query = query.Where(x => x.OwnerUserId == ownerId);
        }
        else if (!canManageAll)
        {
            return Ok(new PagedResponse<PersonnelPersonResponse> { Items = [], HasMore = false });
        }

        var normalizedActiveFilter = (activeFilter ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedActiveFilter is "active" || (activeOnly && string.IsNullOrEmpty(normalizedActiveFilter)))
        {
            query = query.Where(x => x.IsActive);
        }
        else if (normalizedActiveFilter is "inactive")
        {
            query = query.Where(x => !x.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim().ToLower();
            query = query.Where(x =>
                x.FullName.ToLower().Contains(normalizedSearch)
                || (x.Position != null && x.Position.ToLower().Contains(normalizedSearch))
                || (x.TabNumber != null && x.TabNumber.ToLower().Contains(normalizedSearch))
                || (scopeOwnerId == null && _db.Users.Any(u => u.Id == x.OwnerUserId
                    && ((u.DisplayName != null && u.DisplayName.ToLower().Contains(normalizedSearch))
                        || (u.UserName != null && u.UserName.ToLower().Contains(normalizedSearch))
                        || (u.BrigadeNumber != null && u.BrigadeNumber.ToLower().Contains(normalizedSearch))))));
        }

        var (normalizedSkip, normalizedTake) = QueryPagingExtensions.NormalizePaging(skip, take);

        IQueryable<PersonnelPerson> ordered = scopeOwnerId is null
            ? query
                .OrderBy(x => _db.Users.Where(u => u.Id == x.OwnerUserId).Select(u => u.DisplayName).FirstOrDefault())
                .ThenBy(x => x.FullName)
                .ThenBy(x => x.Id)
            : query.OrderBy(x => x.FullName).ThenBy(x => x.Id);

        var page = await ordered
            .Select(x => new PersonnelPersonResponse
            {
                Id = x.Id,
                OwnerUserId = x.OwnerUserId,
                FullName = x.FullName,
                Position = x.Position,
                TabNumber = x.TabNumber,
                IsActive = x.IsActive,
                CreatedAtUtc = x.CreatedAtUtc
            })
            .ToPagedResponseAsync(normalizedSkip, normalizedTake, cancellationToken);

        // Имена владельцев страницы — одним запросом, без N+1.
        var ownerIds = page.Items.Select(x => x.OwnerUserId).Distinct().ToList();
        var owners = await _db.Users.AsNoTracking()
            .Where(u => ownerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.UserName, u.BrigadeNumber })
            .ToListAsync(cancellationToken);
        var ownerNames = owners.ToDictionary(
            u => u.Id,
            u =>
            {
                var name = UserDisplay.Format(u.DisplayName, u.UserName, u.BrigadeNumber);
                return string.IsNullOrEmpty(name) ? u.Id.ToString() : name;
            });
        foreach (var item in page.Items)
        {
            item.OwnerDisplayName = ownerNames.GetValueOrDefault(item.OwnerUserId, item.OwnerUserId.ToString());
        }

        return Ok(page);
    }

    /// <summary>Владельцы персонала: подразделения, заказчики и бригады (имя с номером).</summary>
    [HttpGet("owners")]
    public async Task<ActionResult<List<PersonnelOwnerOptionResponse>>> ListOwners()
    {
        // Список владельцев нужен и персоналу всех, и распорядителю табеля.
        if (!await CanManageAllPersonnelAsync() && !await CanManageTimesheetsAsync())
        {
            return Forbid();
        }

        var departments = await _users.GetUsersInRoleAsync(AppRoles.Department);
        var customers = await _users.GetUsersInRoleAsync(AppRoles.Customer);
        var brigades = await _users.GetUsersInRoleAsync(AppRoles.Brigade);
        var items = departments
            .Concat(customers)
            .Concat(brigades)
            .Where(x => x.IsActive)
            .GroupBy(x => x.Id)
            .Select(g => g.First())
            .Select(x => new PersonnelOwnerOptionResponse
            {
                Id = x.Id,
                UserName = x.UserName ?? string.Empty,
                DisplayName = UserDisplay.Format(x)
            })
            .OrderBy(x => x.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.UserName)
            .ToList();

        return Ok(items);
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<PersonnelPersonResponse>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var entity = await _db.PersonnelPeople.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var canManageAll = await CanManageAllPersonnelAsync();
        if (!CanWriteOwner(entity.OwnerUserId, canManageAll))
        {
            return NotFound();
        }

        return Ok(await MapResponseAsync(entity, cancellationToken));
    }

    [HttpPost]
    public async Task<ActionResult<PersonnelPersonResponse>> Create(
        SavePersonnelPersonRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return BadRequest(new { error = "full_name_required", message = "Укажите ФИО." });
        }

        if (!TryTabNumber(request.TabNumber, out var tabError))
        {
            return BadRequest(new { error = "tab_number_too_long", message = tabError });
        }

        if (!TryResolveOwnerForWrite(request.OwnerUserId, await CanManageAllPersonnelAsync(), out var ownerId, out var ownerError))
        {
            return BadRequest(new { error = "owner_required", message = ownerError });
        }

        if (!await IsDepartmentUserAsync(ownerId))
        {
            return BadRequest(new { error = "owner_not_initiator", message = "Персонал только у пользователей с ролью «Подразделение», «Бригада» или «Заказчик»." });
        }

        var entity = new PersonnelPerson
        {
            Id = Guid.NewGuid(),
            OwnerUserId = ownerId,
            FullName = request.FullName.Trim(),
            Position = NormalizeOptional(request.Position),
            TabNumber = NormalizeOptional(request.TabNumber),
            IsActive = request.IsActive,
            CreatedAtUtc = DateTime.UtcNow
        };

        _db.PersonnelPeople.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, await MapResponseAsync(entity, cancellationToken));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<PersonnelPersonResponse>> Update(
        Guid id,
        SavePersonnelPersonRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.FullName))
        {
            return BadRequest(new { error = "full_name_required", message = "Укажите ФИО." });
        }

        if (!TryTabNumber(request.TabNumber, out var tabError))
        {
            return BadRequest(new { error = "tab_number_too_long", message = tabError });
        }

        var entity = await _db.PersonnelPeople.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var canManageAll = await CanManageAllPersonnelAsync();
        if (!CanWriteOwner(entity.OwnerUserId, canManageAll))
        {
            return Forbid();
        }

        // Владельца записи можно переназначить только на другое подразделение.
        if (canManageAll && request.OwnerUserId is Guid newOwner && newOwner != entity.OwnerUserId)
        {
            if (!await IsDepartmentUserAsync(newOwner))
            {
                return BadRequest(new { error = "owner_not_initiator", message = "Персонал только у подразделений." });
            }

            // Остановки старой бригады больше не должны ссылаться на человека из чужого списка.
            await _db.BrigadeStoppages
                .Where(x => x.MasterPersonId == entity.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.MasterPersonId, (Guid?)null), cancellationToken);
            await _db.BrigadeStoppages
                .Where(x => x.StoppedByPersonId == entity.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.StoppedByPersonId, (Guid?)null), cancellationToken);

            // Так же в проверках бригад: снимки имён остаются, ссылки на человека убираем.
            await _db.BrigadeInspections
                .Where(x => x.MasterPersonId == entity.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.MasterPersonId, (Guid?)null), cancellationToken);
            await _db.BrigadeInspections
                .Where(x => x.CheckerPersonId == entity.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.CheckerPersonId, (Guid?)null), cancellationToken);
            await _db.BrigadeInspections
                .Where(x => x.FixResponsiblePersonId == entity.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.FixResponsiblePersonId, (Guid?)null), cancellationToken);

            entity.OwnerUserId = newOwner;
        }

        entity.FullName = request.FullName.Trim();
        entity.Position = NormalizeOptional(request.Position);
        entity.TabNumber = NormalizeOptional(request.TabNumber);
        entity.IsActive = request.IsActive;

        await _db.SaveChangesAsync(cancellationToken);
        return Ok(await MapResponseAsync(entity, cancellationToken));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var entity = await _db.PersonnelPeople.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        if (!CanWriteOwner(entity.OwnerUserId, await CanManageAllPersonnelAsync()))
        {
            return Forbid();
        }

        // В остановках оставляем снимки имён, ссылки на человека убираем.
        await _db.BrigadeStoppages
            .Where(x => x.MasterPersonId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.MasterPersonId, (Guid?)null), cancellationToken);
        await _db.BrigadeStoppages
            .Where(x => x.StoppedByPersonId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.StoppedByPersonId, (Guid?)null), cancellationToken);

        _db.PersonnelPeople.Remove(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Подразделение → свой список (или чужой по ownerUserId — нужно оператору рейтинга при выборе мастера).
    /// Staff и право «Персонал всех» → owner из query (может быть null = весь список).
    /// </summary>
    private bool TryResolveOwnerScope(Guid? requestedOwnerId, bool canManageAll, out Guid? scopeOwnerId, out string? error)
    {
        error = null;
        scopeOwnerId = null;
        var selfId = GetUserId();

        if (canManageAll)
        {
            scopeOwnerId = requestedOwnerId is Guid id && id != Guid.Empty ? id : null;
            return true;
        }

        if (requestedOwnerId is Guid other && other != Guid.Empty && other != selfId)
        {
            scopeOwnerId = other;
            return true;
        }

        if (selfId is null)
        {
            error = "Не удалось определить пользователя.";
            return false;
        }

        scopeOwnerId = selfId;
        return true;
    }

    private bool TryResolveOwnerForWrite(Guid? requestedOwnerId, bool canManageAll, out Guid ownerId, out string? error)
    {
        error = null;
        ownerId = Guid.Empty;
        var selfId = GetUserId();

        if (canManageAll)
        {
            if (requestedOwnerId is not Guid id || id == Guid.Empty)
            {
                error = "Выберите подразделение, чей персонал редактируете.";
                return false;
            }

            ownerId = id;
            return true;
        }

        if (selfId is null)
        {
            error = "Не удалось определить пользователя.";
            return false;
        }

        // Non-staff не может писать в чужой список.
        ownerId = selfId.Value;
        return true;
    }

    private bool CanWriteOwner(Guid ownerUserId, bool canManageAll)
    {
        if (canManageAll)
        {
            return true;
        }

        var selfId = GetUserId();
        return selfId is not null && selfId == ownerUserId;
    }

    /// <summary>Админ/диспетчер или флаг матрицы CanManageAllPersonnel.</summary>
    private async Task<bool> CanManageAllPersonnelAsync()
    {
        const string cacheKey = "crown.can_manage_all_personnel";
        if (HttpContext.Items.TryGetValue(cacheKey, out var cached) && cached is bool known)
        {
            return known;
        }

        bool result;
        if (IsStaff)
        {
            result = true;
        }
        else
        {
            var user = await _users.GetUserAsync(User);
            result = user is { IsActive: true, CanManageAllPersonnel: true };
        }

        HttpContext.Items[cacheKey] = result;
        return result;
    }

    /// <summary>Админ/диспетчер или флаг матрицы CanManageTimesheets.</summary>
    private async Task<bool> CanManageTimesheetsAsync()
    {
        if (IsStaff)
        {
            return true;
        }

        var user = await _users.GetUserAsync(User);
        return user is { IsActive: true, CanManageTimesheets: true };
    }

    /// <summary>
    /// Владелец персонала: подразделение или бригада (мастера бригад из формы рейтинга — «Добавить»).
    /// Имя метода историческое.
    /// </summary>
    private async Task<bool> IsDepartmentUserAsync(Guid userId)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        return user is not null
            && (await _users.IsInRoleAsync(user, AppRoles.Department)
                || await _users.IsInRoleAsync(user, AppRoles.Brigade)
                || await _users.IsInRoleAsync(user, AppRoles.Customer));
    }

    private async Task<string> ResolveOwnerNameAsync(Guid ownerUserId, CancellationToken cancellationToken)
    {
        var user = await _db.Users.AsNoTracking()
            .Where(x => x.Id == ownerUserId)
            .Select(x => new { x.DisplayName, x.UserName, x.BrigadeNumber })
            .FirstOrDefaultAsync(cancellationToken);
        if (user is null)
        {
            return ownerUserId.ToString();
        }

        var name = UserDisplay.Format(user.DisplayName, user.UserName, user.BrigadeNumber);
        return string.IsNullOrEmpty(name) ? ownerUserId.ToString() : name;
    }

    private async Task<PersonnelPersonResponse> MapResponseAsync(PersonnelPerson entity, CancellationToken cancellationToken) =>
        new()
        {
            Id = entity.Id,
            OwnerUserId = entity.OwnerUserId,
            OwnerDisplayName = await ResolveOwnerNameAsync(entity.OwnerUserId, cancellationToken),
            FullName = entity.FullName,
            Position = entity.Position,
            TabNumber = entity.TabNumber,
            IsActive = entity.IsActive,
            CreatedAtUtc = entity.CreatedAtUtc
        };

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool TryTabNumber(string? value, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (value.Trim().Length > 40)
        {
            error = "Табельный номер — не более 40 символов.";
            return false;
        }

        return true;
    }

    private Guid? GetUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
