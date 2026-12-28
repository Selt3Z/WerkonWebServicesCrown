using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Crown.Contracts.Audit;
using Crown.Contracts.Common;
using Crown.Domain.Entities;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Audit;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Time;

namespace Crown.Features.Audit;

[ApiController]
[Route("api/audit-log")]
[Authorize(Policy = AuthorizationPolicies.ViewAuditLog)]
public sealed class AuditLogController : ControllerBase
{
    public const string ClearConfirmationWord = "ОЧИСТИТЬ";

    private readonly AppDbContext _dbContext;
    private readonly AppTimeZone _appTimeZone;
    private readonly UserManager<ApplicationUser> _users;

    public AuditLogController(
        AppDbContext dbContext,
        AppTimeZone appTimeZone,
        UserManager<ApplicationUser> users)
    {
        _dbContext = dbContext;
        _appTimeZone = appTimeZone;
        _users = users;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResponse<AuditLogItemResponse>>> Get(
        [FromQuery] int? skip,
        [FromQuery] int? take,
        [FromQuery] Guid? userId,
        [FromQuery] string? entityType,
        [FromQuery] DateOnly? dateFrom,
        [FromQuery] DateOnly? dateTo,
        CancellationToken cancellationToken)
    {
        var (normalizedSkip, normalizedTake) = QueryPagingExtensions.NormalizePaging(skip, take);

        var query = _dbContext.AuditLogEntries.AsNoTracking();

        if (userId.HasValue)
        {
            query = query.Where(x => x.UserId == userId.Value);
        }

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            var normalizedEntityType = entityType.Trim();
            query = query.Where(x => x.EntityType == normalizedEntityType);
        }

        if (dateFrom.HasValue)
        {
            var fromUtc = _appTimeZone.ToUtc(dateFrom.Value.ToDateTime(TimeOnly.MinValue));
            query = query.Where(x => x.OccurredAtUtc >= fromUtc);
        }

        if (dateTo.HasValue)
        {
            var toUtc = _appTimeZone.ToUtc(dateTo.Value.AddDays(1).ToDateTime(TimeOnly.MinValue));
            query = query.Where(x => x.OccurredAtUtc < toUtc);
        }

        var response = await query
            .OrderByDescending(x => x.OccurredAtUtc)
            .ThenByDescending(x => x.Id)
            .Select(x => new AuditLogItemResponse
            {
                Id = x.Id,
                OccurredAtUtc = x.OccurredAtUtc,
                UserDisplayName = x.UserDisplayName,
                UserId = x.UserId,
                Action = x.Action,
                EntityType = x.EntityType,
                Summary = x.Summary,
                // Старые записи: User без id; Documentation файл → /documentation вместо preview
                // Guid.Empty — схлопнутая пачка прав, ссылка уже на страницу матрицы.
                EntityUrl = x.EntityType == "User" && x.EntityId != Guid.Empty
                    ? $"/users/edit/{x.EntityId}"
                    : x.EntityType == "Documentation"
                      && x.Summary.StartsWith("Файл:")
                      && (x.EntityUrl == null || x.EntityUrl == "/documentation")
                        ? $"/documentation/preview?fileId={x.EntityId}"
                        : x.EntityUrl
            })
            .ToPagedResponseAsync(normalizedSkip, normalizedTake, cancellationToken);

        return Ok(response);
    }

    [HttpGet("users")]
    public async Task<ActionResult<List<AuditLogUserOptionResponse>>> GetUsers(
        CancellationToken cancellationToken)
    {
        // Не GroupBy по всему журналу: полу-join к Users + индекс UserId.
        var response = await _dbContext.Users.AsNoTracking()
            .Where(u => _dbContext.AuditLogEntries.Any(a => a.UserId == u.Id))
            .OrderBy(u => u.DisplayName)
            .ThenBy(u => u.UserName)
            .Select(u => new AuditLogUserOptionResponse
            {
                UserId = u.Id,
                DisplayName = u.DisplayName != null && u.DisplayName != ""
                    ? u.DisplayName
                    : (u.UserName ?? u.Id.ToString())
            })
            .ToListAsync(cancellationToken);

        return Ok(response);
    }

    /// <summary>Админ: полная очистка журнала (ExecuteDelete) + одна запись об очистке.</summary>
    [HttpPost("clear")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<ActionResult<ClearAuditLogResponse>> Clear(
        [FromBody] ClearAuditLogRequest? request,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(request?.Confirmation?.Trim(), ClearConfirmationWord, StringComparison.Ordinal))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.AuditLogClearConfirmRequired));
        }

        if (string.IsNullOrWhiteSpace(request!.Password))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.PasswordRequired));
        }

        var userIdRaw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(userIdRaw, out var userId))
        {
            return Forbid();
        }

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive)
        {
            return Forbid();
        }

        if (!await _users.CheckPasswordAsync(user, request.Password))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CurrentPasswordInvalid));
        }

        // Без ChangeTracker — иначе удаление сотен тысяч строк пыталось бы аудититься по одной.
        var deleted = await _dbContext.AuditLogEntries.ExecuteDeleteAsync(cancellationToken);

        var displayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName! : user.DisplayName;
        _dbContext.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = DateTime.UtcNow,
            UserId = user.Id,
            UserDisplayName = displayName,
            Action = AuditActions.Cleared,
            EntityType = AuditEntityTypes.AuditLog,
            EntityId = Guid.Empty,
            Summary = $"Журнал очищен (удалено записей: {deleted})",
            EntityUrl = "/history"
        });
        await _dbContext.SaveChangesAsync(cancellationToken);

        return Ok(new ClearAuditLogResponse { Deleted = deleted });
    }
}
