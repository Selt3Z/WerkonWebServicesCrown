using Crown.Contracts.ExecutorAccess;
using Crown.Domain.Entities;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Pbiot;
using Crown.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.ExecutorAccess;

/// <summary>Какому пользователю какие подразделения доступны как исполнитель при подаче заявки.</summary>
[ApiController]
[Route("api/executor-access")]
[Authorize(Policy = AuthorizationPolicies.ManageUsers)]
public sealed class ExecutorAccessController(AppDbContext db, UserManager<ApplicationUser> users) : ControllerBase
{
    /// <summary>Строка-заглушка: ограничение есть, но не отмечен ни один исполнитель.</summary>
    public static readonly Guid None = Guid.Empty;

    [HttpGet]
    public async Task<ActionResult<ExecutorAccessResponse>> Get(CancellationToken cancellationToken)
    {
        var executors = await ExecutorUsersAsync(cancellationToken);
        var access = (await db.UserExecutorAccess.AsNoTracking().ToListAsync(cancellationToken))
            .GroupBy(x => x.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.ExecutorUserId).Where(id => id != None).ToList());

        var rows = new List<ExecutorAccessUser>();
        // Администратор заявки не подаёт в этом списке: строку не показываем.
        foreach (var role in new[] { AppRoles.Dispatcher }.Concat(AppRoles.SwitchableRoles))
        {
            foreach (var user in await users.GetUsersInRoleAsync(role))
            {
                if (PbiotAccountService.IsPbiotUser(user) || rows.Any(r => r.UserId == user.Id))
                {
                    continue;
                }

                var restricted = access.TryGetValue(user.Id, out var ids);
                rows.Add(new ExecutorAccessUser
                {
                    UserId = user.Id,
                    DisplayName = UserDisplay.Format(user),
                    Role = role,
                    BrigadeWorkshop = role == AppRoles.Brigade ? user.BrigadeWorkshop : null,
                    IsActive = user.IsActive,
                    Restricted = restricted,
                    ExecutorIds = ids ?? []
                });
            }
        }

        return new ExecutorAccessResponse
        {
            Executors = executors
                .Select(x => new ExecutorAccessExecutor { Id = x.Id, DisplayName = UserDisplay.Format(x) })
                .ToList(),
            Users = rows
                .OrderByDescending(x => x.IsActive)
                .ThenBy(x => x.BrigadeWorkshop ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    [HttpPut]
    public async Task<IActionResult> Update([FromBody] UpdateExecutorAccessRequest request, CancellationToken cancellationToken)
    {
        var executorIds = (await ExecutorUsersAsync(cancellationToken)).Select(x => x.Id).ToHashSet();
        var adminIds = (await users.GetUsersInRoleAsync(AppRoles.Administrator)).Select(x => x.Id).ToHashSet();
        var userIds = request.Users.Select(x => x.UserId).Where(id => !adminIds.Contains(id)).Distinct().ToList();
        var existing = await db.UserExecutorAccess.Where(x => userIds.Contains(x.UserId)).ToListAsync(cancellationToken);

        foreach (var row in request.Users)
        {
            if (adminIds.Contains(row.UserId))
            {
                continue;
            }

            // Себе заявку не подают; не-исполнители в списке не нужны.
            var chosen = row.ExecutorIds.Where(id => id != row.UserId && executorIds.Contains(id)).Distinct().ToHashSet();
            var current = existing.Where(x => x.UserId == row.UserId).ToList();
            var available = executorIds.Count(id => id != row.UserId);
            // Отмечены все — ограничения нет: новые исполнители будут доступны сами.
            if (chosen.Count == available)
            {
                db.UserExecutorAccess.RemoveRange(current);
                continue;
            }

            if (chosen.Count == 0)
            {
                chosen.Add(None);
            }

            db.UserExecutorAccess.RemoveRange(current.Where(x => !chosen.Contains(x.ExecutorUserId)));
            var have = current.Select(x => x.ExecutorUserId).ToHashSet();
            db.UserExecutorAccess.AddRange(chosen.Where(id => !have.Contains(id))
                .Select(id => new UserExecutorAccess { UserId = row.UserId, ExecutorUserId = id }));
        }

        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<List<ApplicationUser>> ExecutorUsersAsync(CancellationToken cancellationToken) =>
        (await users.GetUsersInRoleAsync(AppRoles.Department))
            .Where(x => x.IsActive && x.CanBeExecutor)
            .OrderBy(x => UserDisplay.Format(x), StringComparer.OrdinalIgnoreCase)
            .ToList();
}
