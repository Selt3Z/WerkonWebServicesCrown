using System.Security.Claims;
using Crown.Contracts.Timesheet;
using Crown.Domain.Entities;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.Timesheet;

/// <summary>
/// Табель бригады или подразделения. Мастер правит уже сохранённую отметку только с комментарием.
/// Админ, системный диспетчер и право «Распорядитель табеля» правят без комментария.
/// </summary>
[ApiController]
[Route("api/timesheet")]
[Authorize(Policy = AuthorizationPolicies.BusinessData)]
public sealed class TimesheetController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;

    public TimesheetController(AppDbContext db, UserManager<ApplicationUser> users)
    {
        _db = db;
        _users = users;
    }

    [HttpGet]
    public async Task<ActionResult<TimesheetMonthResponse>> Get(
        [FromQuery] Guid? ownerUserId,
        [FromQuery] int year,
        [FromQuery] int month,
        CancellationToken cancellationToken)
    {
        if (!TryMonth(year, month, out var start, out var end))
        {
            return BadRequest(new { error = "timesheet_period", message = "Укажите месяц." });
        }

        var scope = await ResolveOwnerAsync(ownerUserId);
        if (scope.Error is not null)
        {
            return scope.Error;
        }

        return Ok(await LoadAsync(scope.OwnerId, year, month, start, end, cancellationToken));
    }

    [HttpPut]
    public async Task<ActionResult<TimesheetMonthResponse>> Save(
        SaveTimesheetRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryMonth(request.Year, request.Month, out var start, out var end))
        {
            return BadRequest(new { error = "timesheet_period", message = "Укажите месяц." });
        }

        var scope = await ResolveOwnerAsync(request.OwnerUserId);
        if (scope.Error is not null)
        {
            return scope.Error;
        }

        var ownerId = scope.OwnerId;

        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var freely = await CanEditFreelyAsync();
        var people = await _db.PersonnelPeople
            .Where(x => x.OwnerUserId == ownerId && x.IsActive)
            .ToDictionaryAsync(x => x.Id, cancellationToken);

        var personIds = people.Keys.ToList();
        var marks = await _db.TimesheetMarks
            .Where(x => personIds.Contains(x.PersonId) && x.WorkDate >= start && x.WorkDate <= end)
            .ToListAsync(cancellationToken);
        var byKey = marks.ToDictionary(x => (x.PersonId, x.WorkDate));

        foreach (var item in request.Marks ?? [])
        {
            if (!people.TryGetValue(item.PersonId, out var person))
            {
                return BadRequest(new { error = "timesheet_person", message = "Сотрудник не из этого списка." });
            }

            if (item.Day < 1 || item.Day > end.Day)
            {
                return BadRequest(new { error = "timesheet_day", message = "Некорректный день." });
            }

            var code = string.IsNullOrWhiteSpace(item.Code) ? null : item.Code.Trim();
            if (code is not null && !TimesheetNorms.IsKnownCode(code))
            {
                return BadRequest(new { error = "timesheet_code", message = "Допустимы 1, 2, В и ДП." });
            }

            if (code is "1" or "2" && !TimesheetNorms.TryHours(person.Position, code, out _, out _))
            {
                return BadRequest(new { error = "timesheet_position", message = $"Для «{person.FullName}» нет нормы часов: укажите должность мастер, бурильщик, помощник бурильщика или машинист." });
            }

            var date = new DateOnly(request.Year, request.Month, item.Day);
            byKey.TryGetValue((person.Id, date), out var existing);
            var oldCode = existing?.Code;
            if (string.Equals(oldCode, code, StringComparison.Ordinal))
            {
                continue;
            }

            var comment = string.IsNullOrWhiteSpace(item.Comment) ? null : item.Comment.Trim();
            // Первичная отметка мастера без комментария. Любая правка уже сохранённого — только с текстом.
            if (!freely && oldCode is not null && (comment is null || comment.Length < TimesheetNorms.MasterCommentMinLength))
            {
                return BadRequest(new
                {
                    error = "timesheet_comment",
                    message = $"Чтобы изменить отметку, напишите комментарий не короче {TimesheetNorms.MasterCommentMinLength} символов."
                });
            }

            if (existing is null && code is not null)
            {
                existing = new TimesheetMark
                {
                    Id = Guid.NewGuid(),
                    PersonId = person.Id,
                    WorkDate = date
                };
                _db.TimesheetMarks.Add(existing);
                byKey[(person.Id, date)] = existing;
            }

            if (existing is not null && code is null)
            {
                _db.TimesheetMarks.Remove(existing);
                byKey.Remove((person.Id, date));
            }
            else if (existing is not null && code is not null)
            {
                existing.Code = code;
                existing.UpdatedAtUtc = DateTime.UtcNow;
                existing.UpdatedByUserId = userId.Value;
            }

            _db.TimesheetMarkChanges.Add(new TimesheetMarkChange
            {
                Id = Guid.NewGuid(),
                PersonId = person.Id,
                WorkDate = date,
                OldCode = oldCode,
                NewCode = code,
                Comment = comment,
                ChangedByUserId = userId.Value,
                ChangedAtUtc = DateTime.UtcNow
            });
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Ok(await LoadAsync(ownerId, request.Year, request.Month, start, end, cancellationToken));
    }

    private async Task<TimesheetMonthResponse> LoadAsync(
        Guid ownerId, int year, int month, DateOnly start, DateOnly end, CancellationToken cancellationToken)
    {
        var people = await _db.PersonnelPeople.AsNoTracking()
            .Where(x => x.OwnerUserId == ownerId && x.IsActive)
            .OrderBy(x => x.FullName)
            .ToListAsync(cancellationToken);
        var ids = people.Select(x => x.Id).ToList();
        var marks = await _db.TimesheetMarks.AsNoTracking()
            .Where(x => ids.Contains(x.PersonId) && x.WorkDate >= start && x.WorkDate <= end)
            .ToListAsync(cancellationToken);
        var changes = await _db.TimesheetMarkChanges.AsNoTracking()
            .Where(x => ids.Contains(x.PersonId) && x.WorkDate >= start && x.WorkDate <= end)
            .OrderByDescending(x => x.ChangedAtUtc)
            .Take(40)
            .ToListAsync(cancellationToken);

        var userIds = changes.Select(x => x.ChangedByUserId).Distinct().ToList();
        var names = await _db.Users.AsNoTracking()
            .Where(x => userIds.Contains(x.Id))
            .Select(x => new { x.Id, x.DisplayName, x.UserName })
            .ToListAsync(cancellationToken);
        var nameById = names.ToDictionary(
            x => x.Id,
            x => string.IsNullOrWhiteSpace(x.DisplayName) ? x.UserName ?? "" : x.DisplayName);

        var marksByPerson = marks.GroupBy(x => x.PersonId).ToDictionary(g => g.Key, g => g.ToList());
        return new TimesheetMonthResponse
        {
            OwnerUserId = ownerId,
            Year = year,
            Month = month,
            CanEditFreely = await CanEditFreelyAsync(),
            CommentMinLength = TimesheetNorms.MasterCommentMinLength,
            People = people.Select(p => new TimesheetPersonRow
            {
                Id = p.Id,
                FullName = p.FullName,
                Position = p.Position,
                TabNumber = p.TabNumber,
                HasNorm = TimesheetNorms.TryHours(p.Position, "1", out _, out _),
                Days = marksByPerson.GetValueOrDefault(p.Id, [])
                    .Select(m => new TimesheetDayMark { Day = m.WorkDate.Day, Code = m.Code })
                    .OrderBy(m => m.Day)
                    .ToList()
            }).ToList(),
            Changes = changes.Select(c => new TimesheetChangeRow
            {
                PersonId = c.PersonId,
                FullName = people.FirstOrDefault(p => p.Id == c.PersonId)?.FullName ?? "",
                WorkDate = c.WorkDate,
                OldCode = c.OldCode,
                NewCode = c.NewCode,
                Comment = c.Comment,
                ChangedBy = nameById.GetValueOrDefault(c.ChangedByUserId, ""),
                ChangedAtUtc = c.ChangedAtUtc
            }).ToList()
        };
    }

    private async Task<(Guid OwnerId, ActionResult? Error)> ResolveOwnerAsync(Guid? ownerUserId)
    {
        var me = GetUserId();
        if (me is null)
        {
            return (Guid.Empty, Unauthorized());
        }

        if (await CanEditFreelyAsync())
        {
            if (ownerUserId is not Guid id || id == Guid.Empty)
            {
                return (Guid.Empty, BadRequest(new { error = "owner_required", message = "Выберите подразделение." }));
            }

            return (id, null);
        }

        // Мастер ведёт только свой список. Роль обычно «Подразделение», галочка в матрице.
        if (await CanFillTimesheetAsync())
        {
            return (me.Value, null);
        }

        return (Guid.Empty, Forbid());
    }

    private async Task<bool> CanEditFreelyAsync()
    {
        if (User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher))
        {
            return true;
        }

        var user = await CurrentUserAsync();
        return user is { IsActive: true, CanManageTimesheets: true };
    }

    private async Task<bool> CanFillTimesheetAsync()
    {
        var user = await CurrentUserAsync();
        return user is { IsActive: true, CanFillTimesheet: true };
    }

    private async Task<ApplicationUser?> CurrentUserAsync()
    {
        var id = GetUserId();
        return id is null ? null : await _users.FindByIdAsync(id.Value.ToString());
    }

    private static bool TryMonth(int year, int month, out DateOnly start, out DateOnly end)
    {
        start = default;
        end = default;
        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            return false;
        }

        start = new DateOnly(year, month, 1);
        end = start.AddMonths(1).AddDays(-1);
        return true;
    }

    private Guid? GetUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }
}
