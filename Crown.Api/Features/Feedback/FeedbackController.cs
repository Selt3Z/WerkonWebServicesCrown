using System.Security.Claims;
using Crown.Contracts.Feedback;
using Crown.Domain.Entities;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.Feedback;

[ApiController]
[Route("api/feedback")]
[Authorize]
public sealed class FeedbackController(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    AttachmentStorageService attachments,
    AppSettingsService settings) : ControllerBase
{
    private const int MaxBodyLength = 8000;
    private const int MaxSectionKeyLength = 64;
    private const int MaxSectionLabelLength = 120;

    [HttpPost]
    public async Task<ActionResult<FeedbackDetailResponse>> Create(
        [FromBody] CreateFeedbackRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var body = (request.Body ?? string.Empty).Trim();
        if (body.Length == 0)
        {
            return BadRequest(new { error = "body_required", message = "Укажите текст сообщения." });
        }

        if (body.Length > MaxBodyLength)
        {
            return BadRequest(new { error = "body_too_long", message = $"Текст длиннее {MaxBodyLength} символов." });
        }

        var user = await users.Users.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == userId.Value, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var sectionKey = NormalizeOptional(request.SectionKey, MaxSectionKeyLength);
        var sectionLabel = NormalizeOptional(request.SectionLabel, MaxSectionLabelLength);
        if (sectionKey is null)
        {
            sectionLabel = null;
        }

        var now = DateTimeOffset.UtcNow;
        var displayName = UserDisplay.Format(user);
        var entity = new FeedbackReport
        {
            Id = Guid.NewGuid(),
            CreatedAt = now,
            LastActivityAt = now,
            AwaitingStaff = true,
            UserId = userId.Value,
            DisplayName = displayName,
            SectionKey = sectionKey,
            SectionLabel = sectionLabel,
            Body = body
        };
        entity.Messages.Add(new FeedbackMessage
        {
            Id = Guid.NewGuid(),
            FeedbackReportId = entity.Id,
            CreatedAt = now,
            AuthorUserId = userId.Value,
            AuthorDisplayName = displayName,
            IsStaff = false,
            Body = body
        });
        db.FeedbackReports.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, MapDetail(entity));
    }

    [HttpPost("{id:guid}/replies")]
    public async Task<ActionResult<FeedbackDetailResponse>> Reply(
        Guid id,
        [FromBody] CreateFeedbackReplyRequest request,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var body = (request.Body ?? string.Empty).Trim();
        if (body.Length == 0)
        {
            return BadRequest(new { error = "body_required", message = "Укажите текст ответа." });
        }

        if (body.Length > MaxBodyLength)
        {
            return BadRequest(new { error = "body_too_long", message = $"Текст длиннее {MaxBodyLength} символов." });
        }

        var report = await db.FeedbackReports
            .Include(x => x.Attachments)
            .Include(x => x.Messages)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        var isAdmin = User.IsInRole(AppRoles.Administrator);
        var isAuthor = report.UserId == userId.Value;
        // Автор, админ и тот, кому админ открыл доступ, могут отвечать в треде.
        if (!isAuthor && !isAdmin && !await IsViewerAsync(report.Id, userId.Value, cancellationToken))
        {
            return Forbid();
        }

        var user = await users.Users.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == userId.Value, cancellationToken);
        if (user is null)
        {
            return Unauthorized();
        }

        var now = DateTimeOffset.UtcNow;
        var authorName = UserDisplay.Format(user);
        if (authorName.Length > 200)
        {
            authorName = authorName[..200];
        }

        // Явный Add: у нового сообщения уже задан Guid, и через коллекцию EF пометит его Modified.
        db.FeedbackMessages.Add(new FeedbackMessage
        {
            Id = Guid.NewGuid(),
            FeedbackReportId = report.Id,
            CreatedAt = now,
            AuthorUserId = userId.Value,
            AuthorDisplayName = authorName,
            IsStaff = isAdmin,
            Body = body
        });
        report.LastActivityAt = now;
        // Админ ответил → ждём пользователя; пользователь → ждём поддержку.
        report.AwaitingStaff = !isAdmin;
        await db.SaveChangesAsync(cancellationToken);

        return Ok(MapDetail(report));
    }

    [HttpPost("{id:guid}/attachments")]
    [RequestSizeLimit(AttachmentStorageOptions.HardRequestBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentStorageOptions.HardRequestBodyBytes)]
    public async Task<ActionResult<FeedbackAttachmentResponse>> UploadAttachment(
        Guid id,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var report = await db.FeedbackReports
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        // Вложения только автор или админ.
        if (report.UserId != userId.Value && !User.IsInRole(AppRoles.Administrator))
        {
            return Forbid();
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "file_required", message = "Файл не передан." });
        }

        var maxBytes = await settings.GetMaxAttachmentFileBytesAsync(cancellationToken);
        if (file.Length > maxBytes)
        {
            var maxMb = await settings.GetMaxAttachmentFileMbAsync(cancellationToken);
            return BadRequest(new
            {
                error = "file_too_large",
                message = $"Файл слишком большой (макс. {maxMb} МБ)."
            });
        }

        await using var stream = file.OpenReadStream();
        var (relative, size) = await attachments.SaveFeedbackAsync(
            id, file.FileName, stream, cancellationToken);

        var attachment = new FeedbackAttachment
        {
            Id = Guid.NewGuid(),
            FeedbackReportId = id,
            FileName = Path.GetFileName(file.FileName),
            ContentType = AttachmentDownload.ResolveContentType(file.FileName),
            SizeBytes = size,
            StoragePath = relative,
            UploadedAt = DateTimeOffset.UtcNow,
            UploadedByUserId = userId
        };
        db.FeedbackAttachments.Add(attachment);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new FeedbackAttachmentResponse
        {
            Id = attachment.Id,
            FileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes
        });
    }

    [HttpGet]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<ActionResult<List<FeedbackListItemResponse>>> List(
        [FromQuery] string? q = null,
        CancellationToken cancellationToken = default)
    {
        var query = db.FeedbackReports.AsNoTracking().AsQueryable();
        var term = (q ?? string.Empty).Trim();
        if (term.Length > 0)
        {
            var like = $"%{term}%";
            query = query.Where(x =>
                EF.Functions.ILike(x.DisplayName, like)
                || EF.Functions.ILike(x.Body, like)
                || x.Messages.Any(m => EF.Functions.ILike(m.Body, like))
                || (x.SectionLabel != null && EF.Functions.ILike(x.SectionLabel, like)));
        }

        var rows = await query
            .OrderByDescending(x => x.LastActivityAt)
            .Select(x => new
            {
                x.Id,
                x.CreatedAt,
                x.LastActivityAt,
                x.AwaitingStaff,
                x.UserId,
                x.DisplayName,
                x.SectionKey,
                x.SectionLabel,
                x.Body,
                LastBody = x.Messages
                    .OrderByDescending(m => m.CreatedAt)
                    .Select(m => m.Body)
                    .FirstOrDefault(),
                AttachmentCount = x.Attachments.Count,
                MessageCount = x.Messages.Count,
                HasStaffReply = x.Messages.Any(m => m.IsStaff),
                ViewerCount = x.Viewers.Count
            })
            .Take(200)
            .ToListAsync(cancellationToken);

        return Ok(rows.Select(x => new FeedbackListItemResponse
        {
            Id = x.Id,
            CreatedAt = x.CreatedAt,
            LastActivityAt = x.LastActivityAt,
            AwaitingStaff = x.AwaitingStaff,
            UserId = x.UserId,
            DisplayName = x.DisplayName,
            SectionKey = x.SectionKey,
            SectionLabel = x.SectionLabel,
            BodyPreview = Preview(x.LastBody ?? x.Body),
            AttachmentCount = x.AttachmentCount,
            MessageCount = x.MessageCount,
            HasStaffReply = x.HasStaffReply,
            ViewerCount = x.ViewerCount
        }).ToList());
    }

    /// <summary>Есть ли обращения, ждущие ответа поддержки (лампочка в боковом меню админа).</summary>
    [HttpGet("awaiting")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<ActionResult<bool>> HasAwaiting(CancellationToken cancellationToken) =>
        await db.FeedbackReports.AsNoTracking().AnyAsync(x => x.AwaitingStaff, cancellationToken);

    /// <summary>Обращения текущего пользователя (не админский список).</summary>
    [HttpGet("mine")]
    public async Task<ActionResult<List<FeedbackListItemResponse>>> ListMine(
        CancellationToken cancellationToken = default)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var rows = await db.FeedbackReports.AsNoTracking()
            .Where(x => x.UserId == userId.Value || x.Viewers.Any(v => v.UserId == userId.Value))
            .OrderByDescending(x => x.LastActivityAt)
            .Select(x => new
            {
                x.Id,
                x.CreatedAt,
                x.LastActivityAt,
                x.AwaitingStaff,
                x.UserId,
                x.DisplayName,
                x.SectionKey,
                x.SectionLabel,
                x.Body,
                LastBody = x.Messages
                    .OrderByDescending(m => m.CreatedAt)
                    .Select(m => m.Body)
                    .FirstOrDefault(),
                AttachmentCount = x.Attachments.Count,
                MessageCount = x.Messages.Count,
                HasStaffReply = x.Messages.Any(m => m.IsStaff)
            })
            .Take(100)
            .ToListAsync(cancellationToken);

        return Ok(rows.Select(x => new FeedbackListItemResponse
        {
            Id = x.Id,
            CreatedAt = x.CreatedAt,
            LastActivityAt = x.LastActivityAt,
            AwaitingStaff = x.AwaitingStaff,
            UserId = x.UserId,
            DisplayName = x.DisplayName,
            SectionKey = x.SectionKey,
            SectionLabel = x.SectionLabel,
            BodyPreview = Preview(x.LastBody ?? x.Body),
            AttachmentCount = x.AttachmentCount,
            MessageCount = x.MessageCount,
            HasStaffReply = x.HasStaffReply,
            Shared = x.UserId != userId.Value
        }).ToList());
    }

    /// <summary>Активные пользователи, которым админ может открыть обращение.</summary>
    [HttpGet("share-candidates")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<ActionResult<List<FeedbackShareCandidateResponse>>> ShareCandidates(
        CancellationToken cancellationToken)
    {
        var rows = await users.Users.AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.DisplayName)
            .ThenBy(x => x.UserName)
            .Select(x => new { x.Id, x.DisplayName, x.UserName, x.BrigadeNumber })
            .Take(500)
            .ToListAsync(cancellationToken);

        return Ok(rows.Select(x => new FeedbackShareCandidateResponse
        {
            Id = x.Id,
            UserName = x.UserName ?? string.Empty,
            DisplayName = UserDisplay.Format(x.DisplayName, x.UserName, x.BrigadeNumber)
        }).ToList());
    }

    [HttpGet("{id:guid}/viewers")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<ActionResult<List<FeedbackViewerResponse>>> ListViewers(
        Guid id,
        CancellationToken cancellationToken)
    {
        var exists = await db.FeedbackReports.AsNoTracking()
            .AnyAsync(x => x.Id == id, cancellationToken);
        if (!exists)
        {
            return NotFound();
        }

        var rows = await db.FeedbackViewers.AsNoTracking()
            .Where(x => x.FeedbackReportId == id)
            .OrderBy(x => x.DisplayName)
            .Select(x => new FeedbackViewerResponse
            {
                UserId = x.UserId,
                DisplayName = x.DisplayName,
                GrantedAt = x.GrantedAt
            })
            .ToListAsync(cancellationToken);
        return Ok(rows);
    }

    [HttpPost("{id:guid}/viewers")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<ActionResult<FeedbackViewerResponse>> GrantViewer(
        Guid id,
        [FromBody] GrantFeedbackViewerRequest request,
        CancellationToken cancellationToken)
    {
        var adminId = GetUserId();
        if (adminId is null)
        {
            return Unauthorized();
        }

        var report = await db.FeedbackReports
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (request.UserId == Guid.Empty)
        {
            return BadRequest(new { error = "user_required", message = "Выберите пользователя." });
        }

        if (request.UserId == report.UserId)
        {
            return BadRequest(new { error = "viewer_is_author", message = "Автор и так видит своё обращение." });
        }

        var target = await users.Users.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == request.UserId, cancellationToken);
        if (target is null || !target.IsActive)
        {
            return BadRequest(new { error = "user_invalid", message = "Пользователь не найден или отключён." });
        }

        var existing = await db.FeedbackViewers
            .SingleOrDefaultAsync(
                x => x.FeedbackReportId == id && x.UserId == request.UserId,
                cancellationToken);
        if (existing is not null)
        {
            return Ok(new FeedbackViewerResponse
            {
                UserId = existing.UserId,
                DisplayName = existing.DisplayName,
                GrantedAt = existing.GrantedAt
            });
        }

        var displayName = UserDisplay.Format(target);
        if (displayName.Length > 200)
        {
            displayName = displayName[..200];
        }

        var viewer = new FeedbackViewer
        {
            Id = Guid.NewGuid(),
            FeedbackReportId = id,
            UserId = target.Id,
            DisplayName = displayName,
            GrantedAt = DateTimeOffset.UtcNow,
            GrantedByUserId = adminId.Value
        };
        db.FeedbackViewers.Add(viewer);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new FeedbackViewerResponse
        {
            UserId = viewer.UserId,
            DisplayName = viewer.DisplayName,
            GrantedAt = viewer.GrantedAt
        });
    }

    [HttpDelete("{id:guid}/viewers/{userId:guid}")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<IActionResult> RevokeViewer(
        Guid id,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var viewer = await db.FeedbackViewers
            .SingleOrDefaultAsync(
                x => x.FeedbackReportId == id && x.UserId == userId,
                cancellationToken);
        if (viewer is null)
        {
            return NotFound();
        }

        db.FeedbackViewers.Remove(viewer);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<FeedbackDetailResponse>> GetById(
        Guid id,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var entity = await db.FeedbackReports.AsNoTracking()
            .Include(x => x.Attachments)
            .Include(x => x.Messages)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        if (!await CanReadAsync(entity.Id, entity.UserId, userId.Value, cancellationToken))
        {
            return Forbid();
        }

        return Ok(MapDetail(entity));
    }

    /// <summary>Админ удаляет обращение вместе с перепиской и файлами.</summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Roles = AppRoles.Administrator)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var report = await db.FeedbackReports
            .Include(x => x.Attachments)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        var paths = report.Attachments.Select(x => x.StoragePath).ToList();
        db.FeedbackReports.Remove(report);
        await db.SaveChangesAsync(cancellationToken);

        foreach (var path in paths)
        {
            attachments.DeleteIfExists(path);
        }

        return NoContent();
    }

    [HttpGet("{id:guid}/attachments/{attachmentId:guid}")]
    public async Task<IActionResult> DownloadAttachment(
        Guid id,
        Guid attachmentId,
        CancellationToken cancellationToken)
    {
        var userId = GetUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var report = await db.FeedbackReports.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (report is null)
        {
            return NotFound();
        }

        if (!await CanReadAsync(report.Id, report.UserId, userId.Value, cancellationToken))
        {
            return Forbid();
        }

        var attachment = await db.FeedbackAttachments.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == attachmentId && x.FeedbackReportId == id,
                cancellationToken);
        if (attachment is null)
        {
            return NotFound();
        }

        var path = attachments.ResolveExistingPath(attachment.StoragePath);
        if (path is null)
        {
            return NotFound();
        }

        return PhysicalFile(
            path,
            AttachmentDownload.ResolveContentType(attachment.FileName),
            attachment.FileName);
    }

    private static FeedbackDetailResponse MapDetail(FeedbackReport entity) => new()
    {
        Id = entity.Id,
        CreatedAt = entity.CreatedAt,
        LastActivityAt = entity.LastActivityAt,
        AwaitingStaff = entity.AwaitingStaff,
        UserId = entity.UserId,
        DisplayName = entity.DisplayName,
        SectionKey = entity.SectionKey,
        SectionLabel = entity.SectionLabel,
        Body = entity.Body,
        Attachments = entity.Attachments
            .OrderBy(a => a.UploadedAt)
            .Select(a => new FeedbackAttachmentResponse
            {
                Id = a.Id,
                FileName = a.FileName,
                ContentType = a.ContentType,
                SizeBytes = a.SizeBytes
            })
            .ToList(),
        Messages = entity.Messages
            .OrderBy(m => m.CreatedAt)
            .Select(m => new FeedbackMessageResponse
            {
                Id = m.Id,
                CreatedAt = m.CreatedAt,
                AuthorUserId = m.AuthorUserId,
                AuthorDisplayName = m.AuthorDisplayName,
                IsStaff = m.IsStaff,
                Body = m.Body
            })
            .ToList()
    };

    private static string Preview(string text)
    {
        var t = (text ?? string.Empty).Trim();
        return t.Length > 160 ? t[..160] + "…" : t;
    }

    private static string? NormalizeOptional(string? value, int maxLen)
    {
        var trimmed = (value ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return null;
        }

        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen];
    }

    private Guid? GetUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    private Task<bool> IsViewerAsync(Guid reportId, Guid userId, CancellationToken cancellationToken) =>
        db.FeedbackViewers.AsNoTracking()
            .AnyAsync(x => x.FeedbackReportId == reportId && x.UserId == userId, cancellationToken);

    private async Task<bool> CanReadAsync(
        Guid reportId,
        Guid authorId,
        Guid userId,
        CancellationToken cancellationToken)
    {
        if (authorId == userId || User.IsInRole(AppRoles.Administrator))
        {
            return true;
        }

        return await IsViewerAsync(reportId, userId, cancellationToken);
    }
}
