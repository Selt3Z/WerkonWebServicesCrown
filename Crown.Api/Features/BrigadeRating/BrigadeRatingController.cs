using System.Globalization;
using System.Security.Claims;
using ClosedXML.Excel;
using Crown.Contracts.BrigadeRating;
using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Contracts.Requests;
using Crown.Domain.Entities;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Audit;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Import;
using Crown.Infrastructure.Persistence;
using CatalogLookup = Crown.Infrastructure.Import.CatalogTextLookup;
using Crown.Infrastructure.Time;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.BrigadeRating;

[ApiController]
[Route("api/brigade-rating")]
[Authorize]
public sealed class BrigadeRatingController(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    AppTimeZone time,
    BrigadeStoppageImportService stoppageImport) : ControllerBase
{
    public const string CatalogClearConfirmationWord = "ОЧИСТИТЬ";

    private static readonly StringComparer CatalogAlphaComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("ru-RU"), CompareOptions.IgnoreCase);

    // ---------- Участники (роль Brigade) ----------

    [HttpGet("brigades")]
    public async Task<ActionResult<List<BrigadeParticipantResponse>>> ListParticipants(
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        // Бригада = роль Brigade (флаг CanViewBrigadeRating — только право смотреть раздел, не признак бригады).
        var brigadeUsers = await users.GetUsersInRoleAsync(AppRoles.Brigade);
        IEnumerable<ApplicationUser> q = brigadeUsers.Where(u => u.IsActive);

        // Staff и оператор видят всех участников; обычная бригада — только себя.
        if (!IsStaff() && !await CanOperateAsync(cancellationToken))
        {
            var uid = CurrentUserId();
            q = q.Where(u => u.Id == uid);
        }

        var items = q
            .OrderBy(u => DisplayOf(u))
            .Select(u => new BrigadeParticipantResponse
            {
                Id = u.Id,
                Name = DisplayOf(u),
                UserName = u.UserName ?? string.Empty,
                Workshop = string.IsNullOrWhiteSpace(u.BrigadeWorkshop) ? null : u.BrigadeWorkshop.Trim(),
                Number = string.IsNullOrWhiteSpace(u.BrigadeNumber) ? null : u.BrigadeNumber.Trim()
            })
            .ToList();

        return Ok(items);
    }

    /// <summary>Активные Department + Customer — «Кто остановил» и подразделение проверяющего.</summary>
    [HttpGet("stopper-orgs")]
    public async Task<ActionResult<List<RequestAssigneeResponse>>> ListStopperOrgs(
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var dept = await users.GetUsersInRoleAsync(AppRoles.Department);
        var cust = await users.GetUsersInRoleAsync(AppRoles.Customer);
        var items = dept.Concat(cust)
            .Where(u => u.IsActive)
            .GroupBy(u => u.Id)
            .Select(g => g.First())
            .OrderBy(u => DisplayOf(u, isBrigade: false))
            .ThenBy(u => u.UserName)
            .Select(u => new RequestAssigneeResponse
            {
                Id = u.Id,
                UserName = u.UserName ?? string.Empty,
                DisplayName = DisplayOf(u, isBrigade: false)
            })
            .ToList();

        return Ok(items);
    }

    /// <summary>Активные заказчики — селект проверяющего и список на /users/customers не смешиваем: оператору рейтинга api/users закрыт.</summary>
    [HttpGet("customers")]
    public async Task<ActionResult<List<RequestAssigneeResponse>>> ListCustomers(
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var items = (await users.GetUsersInRoleAsync(AppRoles.Customer))
            .Where(u => u.IsActive)
            .OrderBy(u => DisplayOf(u, isBrigade: false))
            .ThenBy(u => u.UserName)
            .Select(u => new RequestAssigneeResponse
            {
                Id = u.Id,
                UserName = u.UserName ?? string.Empty,
                DisplayName = DisplayOf(u, isBrigade: false)
            })
            .ToList();

        return Ok(items);
    }

    /// <summary>
    /// Заказчик из формы рейтинга: только название.
    /// Логин — транслит, пароль не задаём (войти нельзя, пока админ не выдаст пароль).
    /// </summary>
    [HttpPost("customers")]
    public async Task<ActionResult<RequestAssigneeResponse>> CreateCustomer(
        [FromBody] CreateRatingCustomerRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var displayName = (request.DisplayName ?? string.Empty).Trim();
        if (displayName.Length == 0)
        {
            return BadRequest(new { error = "customer_name_required", message = "Укажите название заказчика." });
        }

        if (displayName.Length > 200)
        {
            return BadRequest(new { error = "field_too_long", message = "Название заказчика длиннее 200 символов." });
        }

        var existing = (await users.GetUsersInRoleAsync(AppRoles.Customer))
            .FirstOrDefault(u => u.IsActive
                && string.Equals((u.DisplayName ?? string.Empty).Trim(), displayName, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return Ok(new RequestAssigneeResponse
            {
                Id = existing.Id,
                UserName = existing.UserName ?? string.Empty,
                DisplayName = DisplayOf(existing, isBrigade: false)
            });
        }

        var baseLogin = LoginNormalizer.Normalize(LoginTransliterator.FromDisplayName(displayName));
        // Хвост под числовой суффикс, Identity UserName — до 256.
        if (baseLogin.Length > 240)
        {
            baseLogin = baseLogin[..240];
        }

        var login = baseLogin;
        for (var n = 2; await users.FindByNameAsync(login) is not null; n++)
        {
            login = baseLogin + n;
        }

        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = login,
            DisplayName = displayName,
            Email = null,
            EmailConfirmed = false,
            IsActive = true
        };

        // Сначала без пароля: заказчик из рейтинга не должен входить, пока пароль не зададут.
        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            DetachTrackedUsers();
            var password = "Aa1" + Guid.NewGuid().ToString("N")[..10];
            created = await users.CreateAsync(user, password);
        }

        if (!created.Succeeded)
        {
            return BadRequest(ApiErrors.FromIdentityErrors(created.Errors));
        }

        await users.AddToRoleAsync(user, AppRoles.Customer);
        return Ok(new RequestAssigneeResponse
        {
            Id = user.Id,
            UserName = user.UserName ?? string.Empty,
            DisplayName = DisplayOf(user, isBrigade: false)
        });
    }

    // ---------- Справочник пунктов акта ----------

    [HttpGet("act-items")]
    public async Task<ActionResult<StoppageActItemsListResponse>> ListActItems(
        [FromQuery] bool activeOnly = false,
        [FromQuery] string? q = null,
        [FromQuery] int? take = null,
        [FromQuery] int? skip = null,
        [FromQuery] string? ids = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var query = db.StoppageActItems.AsNoTracking().AsQueryable();
        if (activeOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        // Точечная подгрузка выбранных пунктов (форма остановки/проверки).
        if (!string.IsNullOrWhiteSpace(ids))
        {
            var idSet = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .Distinct()
                .Take(100)
                .ToList();
            var byIds = await query
                .Where(x => idSet.Contains(x.Id))
                .Select(x => new StoppageActItemResponse
                {
                    Id = x.Id,
                    Text = x.Text,
                    IsActive = x.IsActive,
                    SortOrder = x.SortOrder
                })
                .ToListAsync(cancellationToken);
            await FillActItemUsageCountsAsync(byIds, cancellationToken);
            return Ok(new StoppageActItemsListResponse { Items = byIds, Total = byIds.Count });
        }

        var term = (q ?? string.Empty).Trim().ToLower();
        if (term.Length > 0)
        {
            // ToLower+Contains — стабильный ILIKE через Npgsql (без ESCAPE-сюрпризов).
            query = query.Where(x => x.Text.ToLower().Contains(term));
        }

        var total = await query.CountAsync(cancellationToken);
        var (t, s) = CatalogItemsQuery.ClampPage(take, skip);
        // Без take — короткие справочники целиком; большие режем DefaultTake (не отдаём 6k в UI).
        if (take is null && total <= CatalogItemsQuery.MaxTake)
        {
            t = total;
            s = 0;
        }

        var items = await query
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Text)
            .Skip(s)
            .Take(t <= 0 ? CatalogItemsQuery.DefaultTake : t)
            .Select(x => new StoppageActItemResponse
            {
                Id = x.Id,
                Text = x.Text,
                IsActive = x.IsActive,
                SortOrder = x.SortOrder
            })
            .ToListAsync(cancellationToken);

        await FillActItemUsageCountsAsync(items, cancellationToken);
        return Ok(new StoppageActItemsListResponse { Items = items, Total = total });
    }

    /// <summary>
    /// Счётчики использования пунктов акта только для ids текущей страницы.
    /// Skiena: Dictionary (hash) — O(1) merge двух GroupBy.
    /// </summary>
    private async Task FillActItemUsageCountsAsync(
        List<StoppageActItemResponse> items,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        var pageIds = items.Select(x => x.Id).ToList();
        var stopCounts = await db.StoppageRemarks.AsNoTracking()
            .Where(r => r.ActItemId != null && pageIds.Contains(r.ActItemId.Value))
            .GroupBy(r => r.ActItemId!.Value)
            .Select(g => new { Id = g.Key, Cnt = g.Count() })
            .ToListAsync(cancellationToken);
        var inspCounts = await db.BrigadeInspectionRemarks.AsNoTracking()
            .Where(r => r.ActItemId != null && pageIds.Contains(r.ActItemId.Value))
            .GroupBy(r => r.ActItemId!.Value)
            .Select(g => new { Id = g.Key, Cnt = g.Count() })
            .ToListAsync(cancellationToken);
        var svCounts = await db.SupervisorViolations.AsNoTracking()
            .Where(r => r.ActItemId != null && pageIds.Contains(r.ActItemId.Value))
            .GroupBy(r => r.ActItemId!.Value)
            .Select(g => new { Id = g.Key, Cnt = g.Count() })
            .ToListAsync(cancellationToken);

        var usage = new Dictionary<Guid, int>(pageIds.Count);
        foreach (var row in stopCounts)
        {
            usage[row.Id] = row.Cnt;
        }

        foreach (var row in inspCounts)
        {
            usage[row.Id] = usage.TryGetValue(row.Id, out var prev) ? prev + row.Cnt : row.Cnt;
        }

        foreach (var row in svCounts)
        {
            usage[row.Id] = usage.TryGetValue(row.Id, out var prev) ? prev + row.Cnt : row.Cnt;
        }

        foreach (var item in items)
        {
            if (usage.TryGetValue(item.Id, out var cnt) && cnt > 0)
            {
                item.UsageCount = cnt;
            }
        }
    }

    [HttpGet("act-items/{id:guid}/usages")]
    public async Task<ActionResult<List<StoppageActItemUsageResponse>>> ListActItemUsages(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var exists = await db.StoppageActItems.AsNoTracking().AnyAsync(x => x.Id == id, cancellationToken);
        if (!exists)
        {
            return NotFound();
        }

        var stoppages = await db.StoppageRemarks.AsNoTracking()
            .Where(r => r.ActItemId == id)
            .Select(r => new StoppageActItemUsageResponse
            {
                Source = "stoppage",
                RecordId = r.BrigadeStoppageId,
                Kind = "Остановка",
                ReportDate = r.Stoppage.ReportDate,
                Brigade = r.Stoppage.BrigadeName,
                SequenceNo = null,
                Comment = r.Comment,
                IsResolved = r.IsResolved
            })
            .ToListAsync(cancellationToken);

        var inspections = await db.BrigadeInspectionRemarks.AsNoTracking()
            .Where(r => r.ActItemId == id)
            .Select(r => new
            {
                r.InspectionId,
                r.Inspection.Kind,
                r.Inspection.ReportDate,
                r.Inspection.BrigadeUserId,
                r.Inspection.BrigadeNumberSnapshot,
                r.Inspection.SequenceNo,
                r.Comment,
                r.IsResolved
            })
            .ToListAsync(cancellationToken);

        var brigadeIds = inspections.Select(x => x.BrigadeUserId).Distinct().ToList();
        var brigadeNames = await db.Users.AsNoTracking()
            .Where(u => brigadeIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.UserName })
            .ToListAsync(cancellationToken);
        var nameById = brigadeNames.ToDictionary(x => x.Id, x => string.IsNullOrWhiteSpace(x.DisplayName) ? x.UserName ?? "" : x.DisplayName);

        var visits = await db.SupervisorViolations.AsNoTracking()
            .Where(r => r.ActItemId == id)
            .Select(r => new StoppageActItemUsageResponse
            {
                Source = "supervisor",
                RecordId = r.VisitId,
                Kind = "Сводка СВ",
                ReportDate = r.Visit.VisitDate,
                Brigade = r.Visit.BrigadeName,
                SequenceNo = null,
                Comment = r.Description,
                IsResolved = null
            })
            .ToListAsync(cancellationToken);

        var rows = new List<StoppageActItemUsageResponse>(stoppages.Count + inspections.Count + visits.Count);
        rows.AddRange(stoppages);
        foreach (var r in inspections)
        {
            var name = nameById.TryGetValue(r.BrigadeUserId, out var display) ? display : "";
            var number = r.BrigadeNumberSnapshot;
            rows.Add(new StoppageActItemUsageResponse
            {
                Source = "inspection",
                RecordId = r.InspectionId,
                Kind = InspectionKindLabel(r.Kind),
                ReportDate = r.ReportDate,
                Brigade = string.IsNullOrWhiteSpace(number) ? name : $"{name} №{number}".Trim(),
                SequenceNo = r.SequenceNo,
                Comment = r.Comment,
                IsResolved = r.IsResolved
            });
        }

        rows.AddRange(visits);

        return Ok(rows
            .OrderByDescending(x => x.ReportDate)
            .ThenBy(x => x.Kind)
            .ThenBy(x => x.Brigade)
            .ToList());
    }

    [HttpPost("act-items")]
    public async Task<ActionResult<StoppageActItemResponse>> CreateActItem(
        [FromBody] SaveStoppageActItemRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var text = (request.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "act_item_text_required", message = "Укажите текст пункта." });
        }

        if (text.Length > 500)
        {
            return BadRequest(new { error = "field_too_long", message = "Поле «Текст» длиннее 500 символов." });
        }

        var maxOrder = await db.StoppageActItems.MaxAsync(x => (int?)x.SortOrder, cancellationToken) ?? 0;
        var entity = new StoppageActItem
        {
            Id = Guid.NewGuid(),
            Text = text,
            IsActive = request.IsActive,
            SortOrder = request.SortOrder > 0 ? request.SortOrder : maxOrder + 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.StoppageActItems.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(ListActItems), MapActItem(entity));
    }

    [HttpPut("act-items/{id:guid}")]
    public async Task<ActionResult<StoppageActItemResponse>> UpdateActItem(
        Guid id,
        [FromBody] SaveStoppageActItemRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var entity = await db.StoppageActItems.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var text = (request.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "act_item_text_required", message = "Укажите текст пункта." });
        }

        if (text.Length > 500)
        {
            return BadRequest(new { error = "field_too_long", message = "Поле «Текст» длиннее 500 символов." });
        }

        entity.Text = text;
        entity.IsActive = request.IsActive;
        if (request.SortOrder > 0)
        {
            entity.SortOrder = request.SortOrder;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(MapActItem(entity));
    }

    [HttpDelete("act-items/{id:guid}")]
    public async Task<IActionResult> DeleteActItem(Guid id, CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var entity = await db.StoppageActItems.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var removedOrder = entity.SortOrder;

        // В остановках: пункт → «Вручную», текст и комментарий сохраняем.
        var linked = await db.StoppageRemarks
            .Where(x => x.ActItemId == id)
            .ToListAsync(cancellationToken);
        foreach (var r in linked)
        {
            r.ActItemId = null;
            r.IsManual = true;
            // Text / Comment не трогаем.
        }

        // Так же для нарушений в проверках: FK уже обнулит ActItemId, добавляем флаг «Вручную».
        var linkedInspection = await db.BrigadeInspectionRemarks
            .Where(x => x.ActItemId == id)
            .ToListAsync(cancellationToken);
        foreach (var r in linkedInspection)
        {
            r.ActItemId = null;
            r.IsManual = true;
        }

        db.StoppageActItems.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);

        // Схлопываем дыру одним UPDATE — без загрузки строк и без N audit Updated.
        if (removedOrder > 0)
        {
            await db.StoppageActItems
                .Where(x => x.SortOrder > removedOrder)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.SortOrder, x => x.SortOrder - 1),
                    cancellationToken);
        }

        return NoContent();
    }

    /// <summary>
    /// Слить дубли: оставляем пункт с меньшим SortOrder, пишем новое имя,
    /// все ссылки в остановках/проверках/сводке СВ переводим на него.
    /// </summary>
    [HttpPost("act-items/merge")]
    public async Task<ActionResult<MergeStoppageActItemsResponse>> MergeActItems(
        [FromBody] MergeStoppageActItemsRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var ids = (request.Ids ?? [])
            .Where(x => x != Guid.Empty)
            .Distinct()
            .ToList();
        if (ids.Count < 2)
        {
            return BadRequest(new { error = "act_item_merge_ids", message = "Отметьте несколько пунктов для объединения." });
        }

        var text = (request.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "act_item_text_required", message = "Укажите текст пункта." });
        }

        if (text.Length > 500)
        {
            return BadRequest(new { error = "field_too_long", message = "Поле «Текст» длиннее 500 символов." });
        }

        var items = await db.StoppageActItems
            .Where(x => ids.Contains(x.Id))
            .ToListAsync(cancellationToken);
        if (items.Count != ids.Count)
        {
            return BadRequest(new { error = "act_item_merge_missing", message = "Один из выбранных пунктов уже удалён." });
        }

        var textLower = text.ToLower();
        var clash = await db.StoppageActItems.AsNoTracking()
            .AnyAsync(x => !ids.Contains(x.Id) && x.Text.ToLower() == textLower, cancellationToken);
        if (clash)
        {
            return BadRequest(new { error = "act_item_merge_duplicate", message = "Пункт с таким текстом уже есть в справочнике." });
        }

        var survivor = items
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .First();
        var dropIds = items.Where(x => x.Id != survivor.Id).Select(x => x.Id).ToList();
        var allIds = items.Select(x => x.Id).ToList();

        survivor.Text = text;
        survivor.IsActive = items.Any(x => x.IsActive);

        var usageUpdated = 0;
        var stopRemarks = await db.StoppageRemarks
            .Where(r => r.ActItemId != null && allIds.Contains(r.ActItemId.Value))
            .ToListAsync(cancellationToken);
        foreach (var r in stopRemarks)
        {
            r.ActItemId = survivor.Id;
            r.Text = text;
            r.IsManual = false;
            usageUpdated++;
        }

        var inspRemarks = await db.BrigadeInspectionRemarks
            .Where(r => r.ActItemId != null && allIds.Contains(r.ActItemId.Value))
            .ToListAsync(cancellationToken);
        foreach (var r in inspRemarks)
        {
            r.ActItemId = survivor.Id;
            r.Text = text;
            r.IsManual = false;
            usageUpdated++;
        }

        var svViolations = await db.SupervisorViolations
            .Where(r => r.ActItemId != null && allIds.Contains(r.ActItemId.Value))
            .ToListAsync(cancellationToken);
        foreach (var r in svViolations)
        {
            r.ActItemId = survivor.Id;
            r.ViolationTypeText = text;
            r.IsManual = false;
            usageUpdated++;
        }

        db.StoppageActItems.RemoveRange(items.Where(x => x.Id != survivor.Id));
        await db.SaveChangesAsync(cancellationToken);

        // InMemory не умеет ExecuteUpdate — перенумеровываем оставшиеся строки в памяти.
        var remaining = await db.StoppageActItems
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.CreatedAt)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        for (var i = 0; i < remaining.Count; i++)
        {
            remaining[i].SortOrder = i + 1;
        }

        await db.SaveChangesAsync(cancellationToken);

        return Ok(new MergeStoppageActItemsResponse
        {
            Id = survivor.Id,
            Text = survivor.Text,
            MergedCount = dropIds.Count + 1,
            UsageUpdated = usageUpdated
        });
    }

    [HttpPost("act-items/import/analyze")]
    [RequestSizeLimit(CatalogLinesImportHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<CatalogLinesImportAnalyzeResponse>> AnalyzeActItemsImport(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        return await AnalyzeCatalogLinesAsync(
            file,
            db.StoppageActItems.AsNoTracking().Select(x => x.Text),
            cancellationToken);
    }

    [HttpPost("act-items/import")]
    [RequestSizeLimit(CatalogLinesImportHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<CatalogLinesImportResponse>> ImportActItems(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "catalog_import_empty", message = "Выберите файл." });
        }

        List<string> lines;
        try
        {
            await using var stream = file.OpenReadStream();
            lines = CatalogLinesImportHelper.Parse(stream, file.FileName);
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(new { error = ex.Code, message = ex.Message });
        }

        if (lines.Count == 0)
        {
            return BadRequest(new { error = "catalog_import_no_data", message = "В файле нет строк для импорта." });
        }

        var existing = await db.StoppageActItems.AsNoTracking()
            .Select(x => x.Text)
            .ToListAsync(cancellationToken);
        var known = existing
            .Select(CatalogLinesImportHelper.NormKey)
            .ToHashSet(StringComparer.Ordinal);

        var maxOrder = await db.StoppageActItems.MaxAsync(x => (int?)x.SortOrder, cancellationToken) ?? 0;
        var now = DateTimeOffset.UtcNow;
        var skipped = 0;
        var uniqueNew = new List<string>(Math.Min(lines.Count, 4096));
        foreach (var text in lines)
        {
            var key = CatalogLinesImportHelper.NormKey(text);
            if (!known.Add(key))
            {
                skipped++;
                continue;
            }

            uniqueNew.Add(text);
        }

        // Начальный SortOrder — по алфавиту (ru-RU), затем хвост после уже существующих.
        uniqueNew.Sort(CatalogAlphaComparer);
        var batch = new List<StoppageActItem>(uniqueNew.Count);
        var detect = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            for (var i = 0; i < uniqueNew.Count; i++)
            {
                batch.Add(new StoppageActItem
                {
                    Id = Guid.NewGuid(),
                    Text = uniqueNew[i],
                    IsActive = true,
                    SortOrder = maxOrder + i + 1,
                    CreatedAt = now
                });
            }

            if (batch.Count > 0)
            {
                db.StoppageActItems.AddRange(batch);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = detect;
        }

        return Ok(new CatalogLinesImportResponse
        {
            Parsed = lines.Count,
            Imported = batch.Count,
            SkippedDuplicates = skipped
        });
    }

    [HttpGet("act-items/export.xlsx")]
    public async Task<IActionResult> ExportActItems(CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var items = await db.StoppageActItems.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Text)
            .ToListAsync(cancellationToken);

        using var workbook = new XLWorkbook();
        WriteCatalogSheet(workbook, "Пункты акта", items.Select(x => (x.SortOrder, x.Text, x.IsActive)));
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(
            stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "act-items.xlsx");
    }

    [HttpPost("act-items/clear")]
    [Authorize(Roles = AppRoles.Administrator)]
    public Task<ActionResult<ClearBrigadeCatalogResponse>> ClearActItems(
        [FromBody] ClearBrigadeCatalogRequest? request,
        CancellationToken cancellationToken) =>
        ClearCatalogAsync(
            request,
            db.StoppageActItems,
            AuditEntityTypes.StoppageActItem,
            "Справочник пунктов акта очищен",
            "/brigade-rating/act-items",
            cancellationToken);

    // ---------- Справочник выполняемых работ ----------

    [HttpGet("work-items")]
    public async Task<ActionResult<StoppageWorkItemsListResponse>> ListWorkItems(
        [FromQuery] bool activeOnly = false,
        [FromQuery] string? q = null,
        [FromQuery] int? take = null,
        [FromQuery] int? skip = null,
        [FromQuery] string? ids = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var query = db.StoppageWorkItems.AsNoTracking().AsQueryable();
        if (activeOnly)
        {
            query = query.Where(x => x.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(ids))
        {
            var idSet = ids.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(s => Guid.TryParse(s, out var g) ? g : Guid.Empty)
                .Where(g => g != Guid.Empty)
                .Distinct()
                .Take(100)
                .ToList();
            var byIds = await query
                .Where(x => idSet.Contains(x.Id))
                .Select(x => new StoppageWorkItemResponse
                {
                    Id = x.Id,
                    Text = x.Text,
                    IsActive = x.IsActive,
                    SortOrder = x.SortOrder
                })
                .ToListAsync(cancellationToken);
            return Ok(new StoppageWorkItemsListResponse { Items = byIds, Total = byIds.Count });
        }

        var term = (q ?? string.Empty).Trim().ToLower();
        if (term.Length > 0)
        {
            query = query.Where(x => x.Text.ToLower().Contains(term));
        }

        var total = await query.CountAsync(cancellationToken);
        var (t, s) = CatalogItemsQuery.ClampPage(take, skip);
        if (take is null && total <= CatalogItemsQuery.MaxTake)
        {
            t = total;
            s = 0;
        }

        var items = await query
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Text)
            .Skip(s)
            .Take(t <= 0 ? CatalogItemsQuery.DefaultTake : t)
            .Select(x => new StoppageWorkItemResponse
            {
                Id = x.Id,
                Text = x.Text,
                IsActive = x.IsActive,
                SortOrder = x.SortOrder
            })
            .ToListAsync(cancellationToken);

        return Ok(new StoppageWorkItemsListResponse { Items = items, Total = total });
    }

    [HttpPost("work-items")]
    public async Task<ActionResult<StoppageWorkItemResponse>> CreateWorkItem(
        [FromBody] SaveStoppageWorkItemRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var text = (request.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "work_item_text_required", message = "Укажите текст работы." });
        }

        if (text.Length > 500)
        {
            return BadRequest(new { error = "field_too_long", message = "Поле «Текст» длиннее 500 символов." });
        }

        var maxOrder = await db.StoppageWorkItems.MaxAsync(x => (int?)x.SortOrder, cancellationToken) ?? 0;
        var entity = new StoppageWorkItem
        {
            Id = Guid.NewGuid(),
            Text = text,
            IsActive = request.IsActive,
            SortOrder = request.SortOrder > 0 ? request.SortOrder : maxOrder + 1,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.StoppageWorkItems.Add(entity);
        await db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(ListWorkItems), MapWorkItem(entity));
    }

    [HttpPut("work-items/{id:guid}")]
    public async Task<ActionResult<StoppageWorkItemResponse>> UpdateWorkItem(
        Guid id,
        [FromBody] SaveStoppageWorkItemRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var entity = await db.StoppageWorkItems.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var text = (request.Text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            return BadRequest(new { error = "work_item_text_required", message = "Укажите текст работы." });
        }

        if (text.Length > 500)
        {
            return BadRequest(new { error = "field_too_long", message = "Поле «Текст» длиннее 500 символов." });
        }

        entity.Text = text;
        entity.IsActive = request.IsActive;
        if (request.SortOrder > 0)
        {
            entity.SortOrder = request.SortOrder;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Ok(MapWorkItem(entity));
    }

    [HttpDelete("work-items/{id:guid}")]
    public async Task<IActionResult> DeleteWorkItem(Guid id, CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var entity = await db.StoppageWorkItems.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var removedOrder = entity.SortOrder;

        // В остановках: работа → «Вручную», снимок WorkDescription сохраняем.
        var linked = await db.BrigadeStoppages
            .Where(x => x.WorkItemId == id)
            .ToListAsync(cancellationToken);
        foreach (var s in linked)
        {
            s.WorkItemId = null;
            s.IsWorkManual = true;
            // WorkDescription не трогаем.
        }

        db.StoppageWorkItems.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);

        if (removedOrder > 0)
        {
            await db.StoppageWorkItems
                .Where(x => x.SortOrder > removedOrder)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.SortOrder, x => x.SortOrder - 1),
                    cancellationToken);
        }

        return NoContent();
    }

    [HttpPost("work-items/import/analyze")]
    [RequestSizeLimit(CatalogLinesImportHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<CatalogLinesImportAnalyzeResponse>> AnalyzeWorkItemsImport(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        return await AnalyzeCatalogLinesAsync(
            file,
            db.StoppageWorkItems.AsNoTracking().Select(x => x.Text),
            cancellationToken);
    }

    [HttpPost("work-items/import")]
    [RequestSizeLimit(CatalogLinesImportHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<CatalogLinesImportResponse>> ImportWorkItems(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "catalog_import_empty", message = "Выберите файл." });
        }

        List<string> lines;
        try
        {
            await using var stream = file.OpenReadStream();
            lines = CatalogLinesImportHelper.Parse(stream, file.FileName);
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(new { error = ex.Code, message = ex.Message });
        }

        if (lines.Count == 0)
        {
            return BadRequest(new { error = "catalog_import_no_data", message = "В файле нет строк для импорта." });
        }

        var existing = await db.StoppageWorkItems.AsNoTracking()
            .Select(x => x.Text)
            .ToListAsync(cancellationToken);
        var known = existing
            .Select(CatalogLinesImportHelper.NormKey)
            .ToHashSet(StringComparer.Ordinal);

        var maxOrder = await db.StoppageWorkItems.MaxAsync(x => (int?)x.SortOrder, cancellationToken) ?? 0;
        var now = DateTimeOffset.UtcNow;
        var skipped = 0;
        var uniqueNew = new List<string>(Math.Min(lines.Count, 4096));
        foreach (var text in lines)
        {
            var key = CatalogLinesImportHelper.NormKey(text);
            if (!known.Add(key))
            {
                skipped++;
                continue;
            }

            uniqueNew.Add(text);
        }

        uniqueNew.Sort(CatalogAlphaComparer);
        var batch = new List<StoppageWorkItem>(uniqueNew.Count);
        var detect = db.ChangeTracker.AutoDetectChangesEnabled;
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            for (var i = 0; i < uniqueNew.Count; i++)
            {
                batch.Add(new StoppageWorkItem
                {
                    Id = Guid.NewGuid(),
                    Text = uniqueNew[i],
                    IsActive = true,
                    SortOrder = maxOrder + i + 1,
                    CreatedAt = now
                });
            }

            if (batch.Count > 0)
            {
                db.StoppageWorkItems.AddRange(batch);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = detect;
        }

        return Ok(new CatalogLinesImportResponse
        {
            Parsed = lines.Count,
            Imported = batch.Count,
            SkippedDuplicates = skipped
        });
    }

    [HttpGet("work-items/export.xlsx")]
    public async Task<IActionResult> ExportWorkItems(CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var items = await db.StoppageWorkItems.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Text)
            .ToListAsync(cancellationToken);

        using var workbook = new XLWorkbook();
        WriteCatalogSheet(workbook, "Выполняемые работы", items.Select(x => (x.SortOrder, x.Text, x.IsActive)));
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return File(
            stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            "work-items.xlsx");
    }

    [HttpPost("work-items/clear")]
    [Authorize(Roles = AppRoles.Administrator)]
    public Task<ActionResult<ClearBrigadeCatalogResponse>> ClearWorkItems(
        [FromBody] ClearBrigadeCatalogRequest? request,
        CancellationToken cancellationToken) =>
        ClearCatalogAsync(
            request,
            db.StoppageWorkItems,
            AuditEntityTypes.StoppageWorkItem,
            "Справочник выполняемых работ очищен",
            "/brigade-rating/work-items",
            cancellationToken);

    // ---------- Stoppages ----------

    [HttpGet("stoppages")]
    public async Task<ActionResult<BrigadeStoppagesPageResponse>> ListStoppages(
        [FromQuery] string? period = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        [FromQuery] Guid? brigadeUserId = null,
        [FromQuery] string? workshop = null,
        [FromQuery] int? skip = null,
        [FromQuery] int? take = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var (periodKey, start, end) = ResolveDashboardPeriod(period, from, to, year, month);
        var (normalizedSkip, normalizedTake) = QueryPagingExtensions.NormalizePaging(skip, take);
        // Полный рейтинг / список: любой с доступом к разделу видит все бригады.
        var seeAll = true;

        var earliestDate = await ScopeStoppages(db.BrigadeStoppages.AsNoTracking(), seeAll)
            .Select(x => (DateOnly?)x.ReportDate)
            .MinAsync(cancellationToken);
        var earliestYear = earliestDate?.Year ?? time.GetToday().Year;

        var query = ScopeStoppages(db.BrigadeStoppages.AsNoTracking()
                .Include(x => x.Remarks)
                .Where(x => x.ReportDate >= start && x.ReportDate <= end), seeAll);

        if (brigadeUserId is Guid bid && bid != Guid.Empty)
        {
            query = query.Where(x => x.BrigadeUserId == bid);
        }

        var workshopIds = await BrigadeListWorkshopFilter.BrigadeIdsAsync(db, workshop, cancellationToken);
        if (workshopIds is not null)
        {
            query = query.Where(x => workshopIds.Contains(x.BrigadeUserId));
        }

        var rows = await query
            .OrderByDescending(x => x.ReportDate)
            .ThenByDescending(x => x.StoppedAt)
            .ThenByDescending(x => x.Id)
            .Skip(normalizedSkip)
            .Take(normalizedTake + 1)
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > normalizedTake;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        var liveNames = await LoadBrigadeDisplayNamesAsync(rows.Select(x => x.BrigadeUserId), cancellationToken);
        var livePeople = await LoadPersonnelLiveAsync(
            rows.SelectMany(x => new Guid?[] { x.MasterPersonId, x.StoppedByPersonId }),
            cancellationToken);
        return Ok(new BrigadeStoppagesPageResponse
        {
            Items = rows.Select(x => MapListItem(x, liveNames, livePeople)).ToList(),
            HasMore = hasMore,
            Period = periodKey,
            PeriodStart = start,
            PeriodEnd = end,
            EarliestYear = earliestYear
        });
    }

    [HttpPost("stoppages/import/preview")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(SpreadsheetImportFileHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<SpreadsheetImportPreviewResponse>> PreviewStoppagesImport(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        if (file is null || file.Length == 0)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.SpreadsheetImportInvalidFile));
        }

        if (file.Length > SpreadsheetImportFileHelper.MaxFileBytes)
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.SpreadsheetImportFileTooLarge));
        }

        try
        {
            await using var stream = file.OpenReadStream();
            using var buffer = new MemoryStream((int)file.Length);
            await stream.CopyToAsync(buffer, cancellationToken);
            return Ok(stoppageImport.Preview(buffer.ToArray(), file.FileName));
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("stoppages/import/analyze")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<ActionResult<SpreadsheetImportAnalyzeResponse>> AnalyzeStoppagesImport(
        [FromBody] SpreadsheetImportCommitRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        try
        {
            return Ok(await stoppageImport.AnalyzeAsync(request, cancellationToken));
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("stoppages/import/commit")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<ActionResult<SpreadsheetImportCommitResponse>> CommitStoppagesImport(
        [FromBody] SpreadsheetImportCommitRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var uid = CurrentUserId();
        if (uid is null)
        {
            return Unauthorized();
        }

        try
        {
            var result = await stoppageImport.CommitAsync(request, uid.Value, cancellationToken);
            return Ok(result);
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpGet("stoppages/{id:guid}")]
    public async Task<ActionResult<BrigadeStoppageDetailResponse>> GetStoppage(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        // Полный рейтинг / список: любой с доступом к разделу видит все бригады.
        var seeAll = true;
        var entity = await ScopeStoppages(db.BrigadeStoppages.AsNoTracking()
                .Include(x => x.Remarks), seeAll)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        var liveNames = await LoadBrigadeDisplayNamesAsync([entity.BrigadeUserId], cancellationToken);
        var livePeople = await LoadPersonnelLiveAsync(
            [entity.MasterPersonId, entity.StoppedByPersonId],
            cancellationToken);
        return Ok(MapDetail(entity, liveNames, livePeople));
    }

    [HttpPost("stoppages")]
    public async Task<ActionResult<BrigadeStoppageDetailResponse>> CreateStoppage(
        [FromBody] SaveBrigadeStoppageRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var built = await BuildStoppageAsync(null, request, cancellationToken);
        if (built.Error is not null)
        {
            return BadRequest(new { error = built.ErrorCode, message = built.Error });
        }

        var entity = built.Entity!;
        if (built.NewRemarks is { Count: > 0 })
        {
            foreach (var remark in built.NewRemarks)
            {
                remark.BrigadeStoppageId = entity.Id;
                entity.Remarks.Add(remark);
            }
        }

        db.BrigadeStoppages.Add(entity);
        DetachTrackedUsers();
        await db.SaveChangesAsync(cancellationToken);
        var createdNames = await LoadBrigadeDisplayNamesAsync([entity.BrigadeUserId], cancellationToken);
        var createdPeople = await LoadPersonnelLiveAsync(
            [entity.MasterPersonId, entity.StoppedByPersonId],
            cancellationToken);
        return CreatedAtAction(nameof(GetStoppage), new { id = entity.Id }, MapDetail(entity, createdNames, createdPeople));
    }

    [HttpPut("stoppages/{id:guid}")]
    public async Task<ActionResult<BrigadeStoppageDetailResponse>> UpdateStoppage(
        Guid id,
        [FromBody] SaveBrigadeStoppageRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        // Без Include(Remarks): иначе после ExecuteDelete трекер ещё держит старые пункты и SaveChanges
        // шлёт DELETE/UPDATE по уже удалённым → DbUpdateConcurrencyException.
        var existing = await db.BrigadeStoppages
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (existing is null)
        {
            return NotFound();
        }

        var built = await BuildStoppageAsync(existing, request, cancellationToken);
        if (built.Error is not null)
        {
            return BadRequest(new { error = built.ErrorCode, message = built.Error });
        }

        await db.StoppageRemarks
            .Where(x => x.BrigadeStoppageId == existing.Id)
            .ExecuteDeleteAsync(cancellationToken);

        foreach (var remark in built.NewRemarks!)
        {
            remark.BrigadeStoppageId = existing.Id;
            db.StoppageRemarks.Add(remark);
        }

        DetachTrackedUsers();
        await db.SaveChangesAsync(cancellationToken);

        var saved = await db.BrigadeStoppages.AsNoTracking()
            .Include(x => x.Remarks)
            .FirstAsync(x => x.Id == id, cancellationToken);
        var savedNames = await LoadBrigadeDisplayNamesAsync([saved.BrigadeUserId], cancellationToken);
        var savedPeople = await LoadPersonnelLiveAsync(
            [saved.MasterPersonId, saved.StoppedByPersonId],
            cancellationToken);
        return Ok(MapDetail(saved, savedNames, savedPeople));
    }

    [HttpPatch("remarks/{id:guid}/resolved")]
    public async Task<ActionResult<StoppageRemarkResponse>> SetRemarkResolved(
        Guid id,
        [FromBody] SetRemarkResolvedRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var remark = await db.StoppageRemarks
            .Include(x => x.Stoppage)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (remark is null)
        {
            return NotFound();
        }

        if (!IsStaff() && !await CanOperateAsync(cancellationToken))
        {
            var uid = CurrentUserId();
            if (remark.Stoppage.BrigadeUserId != uid)
            {
                return Forbid();
            }
        }

        remark.IsResolved = request.IsResolved;
        remark.ResolvedAt = request.IsResolved ? DateTimeOffset.UtcNow : null;
        await db.SaveChangesAsync(cancellationToken);

        return Ok(MapRemark(remark));
    }

    [HttpDelete("stoppages/{id:guid}")]
    public async Task<IActionResult> DeleteStoppage(Guid id, CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync(cancellationToken))
        {
            return Forbid();
        }

        var entity = await db.BrigadeStoppages.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        db.BrigadeStoppages.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    // ---------- Dashboard + export ----------

    [HttpGet("dashboard")]
    public async Task<ActionResult<BrigadeRatingDashboardResponse>> Dashboard(
        [FromQuery] string? period = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var (periodKey, start, end) = ResolveDashboardPeriod(period, from, to, year, month);
        var (prevStart, prevEnd) = PreviousPeriodBounds(periodKey, start, end);
        // Полный рейтинг / список: любой с доступом к разделу видит все бригады.
        var seeAll = true;

        var earliestStop = await ScopeStoppages(db.BrigadeStoppages.AsNoTracking(), seeAll)
            .Select(x => (DateOnly?)x.ReportDate)
            .MinAsync(cancellationToken);
        var earliestInsp = await db.BrigadeInspections.AsNoTracking()
            .Select(x => (DateOnly?)x.ReportDate)
            .MinAsync(cancellationToken);
        var earliestSv = await db.SupervisorVisits.AsNoTracking()
            .Select(x => (DateOnly?)x.VisitDate)
            .MinAsync(cancellationToken);
        var earliestDate = new[] { earliestStop, earliestInsp, earliestSv }
            .Where(x => x is not null)
            .Select(x => x!.Value)
            .DefaultIfEmpty(time.GetToday())
            .Min();
        var earliestYear = earliestDate.Year;

        var rows = await ScopeStoppages(db.BrigadeStoppages.AsNoTracking()
                .Include(x => x.Remarks)
                .Where(x => x.ReportDate >= start && x.ReportDate <= end), seeAll)
            .ToListAsync(cancellationToken);

        // Предыдущий период — только агрегаты в SQL, без Include Remarks в CLR.
        var prevQuery = ScopeStoppages(
            db.BrigadeStoppages.AsNoTracking()
                .Where(x => x.ReportDate >= prevStart && x.ReportDate <= prevEnd),
            seeAll);
        var prevStoppageCount = await prevQuery.CountAsync(cancellationToken);
        var prevHours = prevStoppageCount == 0
            ? 0m
            : await prevQuery.SumAsync(x => x.Hours, cancellationToken);
        var prevRemarkQuery = ScopeStoppages(
                db.BrigadeStoppages.AsNoTracking()
                    .Where(x => x.ReportDate >= prevStart && x.ReportDate <= prevEnd),
                seeAll)
            .SelectMany(x => x.Remarks);
        var prevRemarkCount = await prevRemarkQuery.CountAsync(cancellationToken);
        var prevResolved = prevRemarkCount == 0
            ? 0
            : await prevRemarkQuery.CountAsync(r => r.IsResolved, cancellationToken);
        var prevUnresolved = prevRemarkCount - prevResolved;
        var prevAverageHours = prevStoppageCount == 0
            ? 0m
            : Math.Round(
                await prevQuery.Where(x => x.RestartedAt != null).Select(x => (decimal?)x.Hours).AverageAsync(cancellationToken) ?? 0m,
                2);

        var remarkFlat = rows.SelectMany(x => x.Remarks).ToList();
        var resolved = remarkFlat.Count(x => x.IsResolved);
        var unresolved = remarkFlat.Count(x => !x.IsResolved);
        // Часы карточки/рейтинга: остановки + «Остановка работ, ч» из сводки СВ.

        // Проверки + ППК: устранение на каждом нарушении (IsResolved).
        var inspections = await db.BrigadeInspections.AsNoTracking()
            .Include(x => x.Remarks)
            .Where(x => x.ReportDate >= start && x.ReportDate <= end)
            .ToListAsync(cancellationToken);
        var prevInspections = await db.BrigadeInspections.AsNoTracking()
            .Include(x => x.Remarks)
            .Where(x => x.ReportDate >= prevStart && x.ReportDate <= prevEnd)
            .ToListAsync(cancellationToken);

        // Сводка супервайзера — нарушения без флага «устранено» считаем открытыми.
        var svVisits = await db.SupervisorVisits.AsNoTracking()
            .Include(x => x.Violations)
            .Where(x => x.VisitDate >= start && x.VisitDate <= end)
            .ToListAsync(cancellationToken);
        var prevSvVisits = await db.SupervisorVisits.AsNoTracking()
            .Include(x => x.Violations)
            .Where(x => x.VisitDate >= prevStart && x.VisitDate <= prevEnd)
            .ToListAsync(cancellationToken);

        // Нарушения = остановки + проверки/ППК + сводка СВ.
        var inspClaimTexts = inspections
            .SelectMany(insp => insp.Remarks.Select(r => (Text: r.Text, Resolved: r.IsResolved)))
            .ToList();
        var stopClaimTexts = remarkFlat
            .Select(r => (Text: r.Text, Resolved: r.IsResolved))
            .ToList();
        var svClaimTexts = svVisits
            .SelectMany(v => v.Violations.Select(x => (Text: x.ViolationTypeText, Resolved: false)))
            .ToList();
        var allClaimTexts = stopClaimTexts.Concat(inspClaimTexts).Concat(svClaimTexts).ToList();
        var claimCount = allClaimTexts.Count;
        var resolvedClaims = allClaimTexts.Count(x => x.Resolved);
        var unresolvedClaims = claimCount - resolvedClaims;

        var prevInspClaimTexts = prevInspections
            .SelectMany(insp => insp.Remarks.Select(r => (Text: r.Text, Resolved: r.IsResolved)))
            .ToList();
        var prevSvClaimTexts = prevSvVisits
            .SelectMany(v => v.Violations.Select(x => (Text: x.ViolationTypeText, Resolved: false)))
            .ToList();
        // Предыдущий период по остановкам уже посчитан (prevRemarkCount / prevResolved).
        var prevClaimCount = prevRemarkCount + prevInspClaimTexts.Count + prevSvClaimTexts.Count;
        var prevResolvedClaims = prevResolved + prevInspClaimTexts.Count(x => x.Resolved);
        var prevUnresolvedClaims = prevClaimCount - prevResolvedClaims;

        // Имя бригады для UI — всегда live (снимок в строке остановки мог быть без №).
        var liveNames = await LoadBrigadeDisplayNamesAsync(
            rows.Select(x => x.BrigadeUserId)
                .Concat(inspections.Select(x => x.BrigadeUserId))
                .Concat(svVisits.Select(x => x.BrigadeUserId)),
            cancellationToken);

        var stoppageByBrigade = rows.GroupBy(x => x.BrigadeUserId).ToDictionary(g => g.Key, g => g.ToList());
        var claimsByBrigade = inspections.GroupBy(x => x.BrigadeUserId).ToDictionary(g => g.Key, g => g.ToList());
        var svByBrigade = svVisits.GroupBy(x => x.BrigadeUserId).ToDictionary(g => g.Key, g => g.ToList());
        var allBrigadeIds = stoppageByBrigade.Keys
            .Union(claimsByBrigade.Keys)
            .Union(svByBrigade.Keys)
            .ToList();
        var brigadeWorkshops = await LoadBrigadeWorkshopsAsync(allBrigadeIds, cancellationToken);

        // Мастер в рейтинге — из персонала бригады (сводка СВ и пустые проверки не несут ФИО).
        var personnelByBrigade = await LoadBrigadePersonnelAsync(allBrigadeIds, cancellationToken);

        var ranking = allBrigadeIds
            .Select(id =>
            {
                stoppageByBrigade.TryGetValue(id, out var stops);
                claimsByBrigade.TryGetValue(id, out var insps);
                svByBrigade.TryGetValue(id, out var svs);
                stops ??= [];
                insps ??= [];
                svs ??= [];

                var stopRemarks = stops.SelectMany(x => x.Remarks).ToList();
                var openStop = stopRemarks.Count(r => !r.IsResolved);
                var svViolations = svs.SelectMany(x => x.Violations).ToList();
                var stoppageHours = stops.Sum(x => x.Hours);
                var stoppages = stops.Count;
                var inspRemarks = insps.SelectMany(x => x.Remarks).ToList();
                var openInsp = insps.SelectMany(i => i.Remarks).Count(r => !r.IsResolved);
                var openSv = svViolations.Count; // в сводке СВ нет флага устранения
                var claimTotal = stopRemarks.Count + inspRemarks.Count + svViolations.Count;
                var openClaim = openStop + openInsp + openSv;
                var resolvedClaim = claimTotal - openClaim;
                var penaltyHours = svViolations.Sum(x => x.PenaltyHours);
                var penaltyCount = svViolations.Count(x => x.PenaltyHours > 0);
                var ppkCount = insps.Count(x => x.Kind == BrigadeInspectionKind.Ppk);
                var uppCount = insps.Count(x => x.IsUpp);
                // Проверки: виды кроме ППК, плюс записи сводки СВ.
                var inspectionCount = insps.Count(x => x.Kind != BrigadeInspectionKind.Ppk) + svs.Count;
                personnelByBrigade.TryGetValue(id, out var brigadePeople);
                var master = BrigadeMasterLookup.Resolve(
                    brigadePeople,
                    SnapshotMasterNames(stops, insps));
                var snapshotName = stops.FirstOrDefault()?.BrigadeName
                    ?? svs.FirstOrDefault()?.BrigadeName
                    ?? string.Empty;
                // Скор = часы остановок + часы штрафов СВ (больше = хуже). Остальное только info.
                var score = stoppageHours + penaltyHours;
                return new BrigadeRankItemResponse
                {
                    BrigadeUserId = id,
                    BrigadeName = ResolveBrigadeDisplayName(id, snapshotName, liveNames),
                    MasterName = master,
                    Workshop = brigadeWorkshops.GetValueOrDefault(id),
                    StoppageCount = stoppages,
                    RemarkCount = stopRemarks.Count,
                    UnresolvedRemarkCount = openStop,
                    ClaimCount = claimTotal,
                    UnresolvedClaimCount = openClaim,
                    ResolvedClaimCount = resolvedClaim,
                    InspectionCount = inspectionCount,
                    PpkCount = ppkCount,
                    UppCount = uppCount,
                    PenaltyCount = penaltyCount,
                    PenaltyHours = penaltyHours,
                    TotalHours = stoppageHours,
                    Score = score
                };
            })
            .OrderBy(x => x.Score)
            .ThenBy(x => x.BrigadeName)
            .ToList();

        // Топ нарушений — остановки + проверки + ППК + сводка СВ.
        var topClaims = allClaimTexts
            .Where(x => !string.IsNullOrWhiteSpace(x.Text))
            .GroupBy(x => x.Text.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new RemarkTopItemResponse
            {
                Text = g.First().Text.Trim(),
                Count = g.Count()
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Text)
            .Take(10)
            .ToList();

        // Топ по тексту работы; пустые (не указана) пропускаем.
        var workGroups = rows
            .Where(x => !string.IsNullOrWhiteSpace(x.WorkDescription))
            .GroupBy(x => x.WorkDescription.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new WorkTopItemResponse
            {
                Text = g.First().WorkDescription.Trim(),
                Count = g.Count(),
                TotalHours = g.Sum(x => x.Hours)
            })
            .ToList();

        var topWorks = workGroups
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Text)
            .Take(10)
            .ToList();

        var topWorksByHours = workGroups
            .OrderByDescending(x => x.TotalHours)
            .ThenByDescending(x => x.Count)
            .ThenBy(x => x.Text)
            .Take(10)
            .ToList();

        var topStoppers = rows
            .GroupBy(x => string.IsNullOrWhiteSpace(x.StoppedByName) ? "—" : x.StoppedByName.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => new StopperTopItemResponse
            {
                Name = g.First().StoppedByName.Trim().Length > 0 ? g.First().StoppedByName.Trim() : "—",
                StoppageCount = g.Count(),
                TotalHours = g.Sum(x => x.Hours)
            })
            .OrderByDescending(x => x.StoppageCount)
            .ThenByDescending(x => x.TotalHours)
            .ThenBy(x => x.Name)
            .Take(10)
            .ToList();

        return Ok(new BrigadeRatingDashboardResponse
        {
            Period = periodKey,
            EarliestYear = earliestYear,
            PeriodStart = start,
            PeriodEnd = end,
            StoppageCount = rows.Count,
            RemarkCount = remarkFlat.Count,
            ResolvedRemarkCount = resolved,
            UnresolvedRemarkCount = unresolved,
            TotalHours = rows.Sum(x => x.Hours) + svVisits.SelectMany(v => v.Violations).Sum(x => x.StopHours),
            ResolutionRatePercent = Percent(resolved, remarkFlat.Count),
            AverageHours = AverageHours(rows),
            ClaimCount = claimCount,
            ResolvedClaimCount = resolvedClaims,
            UnresolvedClaimCount = unresolvedClaims,
            ClaimResolutionRatePercent = Percent(resolvedClaims, claimCount),
            InspectionCount = inspections.Count(x => x.Kind != BrigadeInspectionKind.Ppk) + svVisits.Count,
            PpkCount = inspections.Count(x => x.Kind == BrigadeInspectionKind.Ppk),
            UppCount = inspections.Count(x => x.IsUpp),
            PdkCount = inspections.Count(x => x.Kind == BrigadeInspectionKind.Pdk),
            OknCount = inspections.Count(x => x.Kind == BrigadeInspectionKind.Okn),
            PeriodComparison = new BrigadeRatingPeriodComparisonResponse
            {
                PreviousPeriodStart = prevStart,
                PreviousPeriodEnd = prevEnd,
                PreviousStoppageCount = prevStoppageCount,
                PreviousRemarkCount = prevRemarkCount,
                PreviousResolvedRemarkCount = prevResolved,
                PreviousUnresolvedRemarkCount = prevUnresolved,
                PreviousTotalHours = prevHours,
                PreviousResolutionRatePercent = Percent(prevResolved, prevRemarkCount),
                PreviousAverageHours = prevAverageHours,
                PreviousClaimCount = prevClaimCount,
                PreviousResolvedClaimCount = prevResolvedClaims,
                PreviousUnresolvedClaimCount = prevUnresolvedClaims,
                PreviousClaimResolutionRatePercent = Percent(prevResolvedClaims, prevClaimCount),
                PreviousInspectionCount = prevInspections.Count
            },
            DailyTrend = BuildDailyTrend(periodKey, start, end, rows, inspections, svVisits),
            TopStoppers = topStoppers,
            BrigadeRanking = ranking,
            TopClaims = topClaims,
            TopRemarks = topClaims,
            TopWorks = topWorks,
            TopWorksByHours = topWorksByHours,
            // Список остановок — отдельная страница /brigade-rating/stoppages.
            Stoppages = []
        });
    }

    /// <summary>
    /// Связанные записи для строки топа: kind=claim|work|workHours|stopper, key=текст.
    /// </summary>
    [HttpGet("dashboard/top-details")]
    public async Task<ActionResult<BrigadeTopDetailsResponse>> TopDetails(
        [FromQuery] string kind,
        [FromQuery] string key,
        [FromQuery] string? period = null,
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] int? year = null,
        [FromQuery] int? month = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var kindKey = (kind ?? string.Empty).Trim().ToLowerInvariant();
        if (kindKey is not ("claim" or "work" or "workhours" or "stopper"))
        {
            return BadRequest(new { error = "kind_invalid", message = "kind: claim|work|workHours|stopper." });
        }

        var matchKey = (key ?? string.Empty).Trim();
        if (matchKey.Length == 0)
        {
            return BadRequest(new { error = "key_required", message = "Укажите key." });
        }

        var (_, start, end) = ResolveDashboardPeriod(period, from, to, year, month);
        var seeAll = true;

        var stoppages = await ScopeStoppages(db.BrigadeStoppages.AsNoTracking()
                .Include(x => x.Remarks)
                .Where(x => x.ReportDate >= start && x.ReportDate <= end), seeAll)
            .ToListAsync(cancellationToken);

        var liveNames = await LoadBrigadeDisplayNamesAsync(
            stoppages.Select(x => x.BrigadeUserId),
            cancellationToken);

        var items = new List<BrigadeTopDetailItemResponse>();

        if (kindKey is "work" or "workhours")
        {
            foreach (var s in stoppages
                .Where(x => string.Equals(x.WorkDescription.Trim(), matchKey, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.ReportDate)
                .ThenByDescending(x => x.Hours))
            {
                items.Add(new BrigadeTopDetailItemResponse
                {
                    Source = "stoppage",
                    Id = s.Id,
                    ReportDate = s.ReportDate,
                    BrigadeName = ResolveBrigadeDisplayName(s.BrigadeUserId, s.BrigadeName, liveNames),
                    Hours = s.Hours,
                    Summary = string.IsNullOrWhiteSpace(s.StoppedByName) ? null : s.StoppedByName.Trim()
                });
            }
        }
        else if (kindKey == "stopper")
        {
            var stopperName = string.Equals(matchKey, "—", StringComparison.Ordinal) ? string.Empty : matchKey;
            foreach (var s in stoppages
                .Where(x =>
                {
                    var n = string.IsNullOrWhiteSpace(x.StoppedByName) ? string.Empty : x.StoppedByName.Trim();
                    return string.Equals(n, stopperName, StringComparison.OrdinalIgnoreCase)
                        || (stopperName.Length == 0 && n.Length == 0);
                })
                .OrderByDescending(x => x.ReportDate)
                .ThenByDescending(x => x.Hours))
            {
                items.Add(new BrigadeTopDetailItemResponse
                {
                    Source = "stoppage",
                    Id = s.Id,
                    ReportDate = s.ReportDate,
                    BrigadeName = ResolveBrigadeDisplayName(s.BrigadeUserId, s.BrigadeName, liveNames),
                    Hours = s.Hours,
                    Summary = string.IsNullOrWhiteSpace(s.WorkDescription) ? null : s.WorkDescription.Trim()
                });
            }
        }
        else // claim
        {
            foreach (var s in stoppages
                .Where(x => x.Remarks.Any(r =>
                    string.Equals(r.Text.Trim(), matchKey, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(x => x.ReportDate))
            {
                items.Add(new BrigadeTopDetailItemResponse
                {
                    Source = "stoppage",
                    Id = s.Id,
                    ReportDate = s.ReportDate,
                    BrigadeName = ResolveBrigadeDisplayName(s.BrigadeUserId, s.BrigadeName, liveNames),
                    Hours = s.Hours,
                    Summary = "Остановка"
                });
            }

            var inspections = await db.BrigadeInspections.AsNoTracking()
                .Include(x => x.Remarks)
                .Where(x => x.ReportDate >= start && x.ReportDate <= end)
                .ToListAsync(cancellationToken);

            var inspIds = inspections.Select(x => x.BrigadeUserId);
            var inspNames = await LoadBrigadeDisplayNamesAsync(
                stoppages.Select(x => x.BrigadeUserId).Concat(inspIds),
                cancellationToken);

            foreach (var insp in inspections
                .Where(x => x.Remarks.Any(r =>
                    string.Equals(r.Text.Trim(), matchKey, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(x => x.ReportDate))
            {
                var snap = string.IsNullOrWhiteSpace(insp.BrigadeNumberSnapshot)
                    ? string.Empty
                    : insp.BrigadeNumberSnapshot;
                items.Add(new BrigadeTopDetailItemResponse
                {
                    Source = "inspection",
                    Id = insp.Id,
                    ReportDate = insp.ReportDate,
                    BrigadeName = ResolveBrigadeDisplayName(insp.BrigadeUserId, snap, inspNames),
                    Hours = null,
                    Summary = InspectionKindLabel(insp.Kind),
                    InspectionKind = insp.Kind.ToString()
                });
            }

            var svVisits = await db.SupervisorVisits.AsNoTracking()
                .Include(x => x.Violations)
                .Where(x => x.VisitDate >= start && x.VisitDate <= end)
                .ToListAsync(cancellationToken);
            var svNames = await LoadBrigadeDisplayNamesAsync(
                svVisits.Select(x => x.BrigadeUserId),
                cancellationToken);

            foreach (var visit in svVisits
                .Where(x => x.Violations.Any(v =>
                    string.Equals(v.ViolationTypeText.Trim(), matchKey, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(x => x.VisitDate))
            {
                var matchedHours = visit.Violations
                    .Where(v => string.Equals(v.ViolationTypeText.Trim(), matchKey, StringComparison.OrdinalIgnoreCase))
                    .Sum(v => v.StopHours);
                items.Add(new BrigadeTopDetailItemResponse
                {
                    Source = "supervisor",
                    Id = visit.Id,
                    ReportDate = visit.VisitDate,
                    BrigadeName = ResolveBrigadeDisplayName(visit.BrigadeUserId, visit.BrigadeName, svNames),
                    Hours = matchedHours == 0 ? null : matchedHours,
                    Summary = "Сводка СВ"
                });
            }

            items = items
                .OrderByDescending(x => x.ReportDate)
                .ThenBy(x => x.Source)
                .ToList();
        }

        return Ok(new BrigadeTopDetailsResponse
        {
            Kind = kindKey,
            Key = matchKey,
            Items = items
        });
    }

    private static string InspectionKindLabel(BrigadeInspectionKind kind) => kind switch
    {
        BrigadeInspectionKind.Supervising => "Надзор",
        BrigadeInspectionKind.Pdk => "ПДК",
        BrigadeInspectionKind.Pbiot => "ПБиОТ",
        BrigadeInspectionKind.Ppk => "ППК",
        BrigadeInspectionKind.Okn => "ОКН",
        _ => kind.ToString()
    };

    [HttpGet("export.xlsx")]
    public async Task<IActionResult> ExportXlsx(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid? brigadeUserId = null,
        [FromQuery] string? workshop = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(cancellationToken))
        {
            return Forbid();
        }

        var (start, end) = ResolvePeriod(from, to);
        // Полный рейтинг / список: любой с доступом к разделу видит все бригады.
        var seeAll = true;
        var exportQuery = ScopeStoppages(db.BrigadeStoppages.AsNoTracking()
                .Include(x => x.Remarks)
                .Where(x => x.ReportDate >= start && x.ReportDate <= end), seeAll);
        if (brigadeUserId is Guid bid && bid != Guid.Empty)
        {
            exportQuery = exportQuery.Where(x => x.BrigadeUserId == bid);
        }

        var workshopIds = await BrigadeListWorkshopFilter.BrigadeIdsAsync(db, workshop, cancellationToken);
        if (workshopIds is not null)
        {
            exportQuery = exportQuery.Where(x => workshopIds.Contains(x.BrigadeUserId));
        }

        var rows = await exportQuery
            .OrderBy(x => x.ReportDate)
            .ThenBy(x => x.StoppedAt)
            .ToListAsync(cancellationToken);

        var liveNames = await LoadBrigadeDisplayNamesAsync(rows.Select(x => x.BrigadeUserId), cancellationToken);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Анализ остановок");
        ws.Cell(1, 1).Value = "№ п/п";
        ws.Cell(1, 2).Value = "Дата\n(отчетные сутки)";
        ws.Cell(1, 3).Value = "Бригада";
        ws.Cell(1, 4).Value = "ФИО\nМастера";
        ws.Cell(1, 5).Value = "Должность\nФИО\n(кто остановил бригаду)";
        ws.Cell(1, 6).Value = "Время остановки";
        ws.Cell(1, 7).Value = "Время запуска";
        ws.Cell(1, 8).Value = "Общее количество часов";
        ws.Cell(1, 9).Value = "Количество пунктов";
        ws.Cell(1, 10).Value = "Выполняемая работа";
        ws.Cell(1, 11).Value = "Пункты по Акту предписания\n(Из за чего остановлена бригада)";
        ws.Range(1, 1, 1, 11).Style.Font.Bold = true;
        ws.Range(1, 1, 1, 11).Style.Alignment.WrapText = true;

        var n = 1;
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var excelRow = i + 2;
            var remarks = row.Remarks.OrderBy(x => x.SortOrder).ThenBy(x => x.Text).ToList();
            // Каждый пункт с новой строки; комментарий справочника — в скобках.
            var remarkText = string.Join(
                "\n",
                remarks.Select((r, idx) => FormatRemarkForExcel(idx + 1, r)));

            ws.Cell(excelRow, 1).Value = n++;
            ws.Cell(excelRow, 2).Value = row.ReportDate.ToDateTime(TimeOnly.MinValue);
            ws.Cell(excelRow, 2).Style.DateFormat.Format = "dd.MM.yyyy";
            ws.Cell(excelRow, 3).Value = ResolveBrigadeDisplayName(row.BrigadeUserId, row.BrigadeName, liveNames);
            ws.Cell(excelRow, 4).Value = row.MasterName;
            ws.Cell(excelRow, 5).Value = row.StoppedByName;
            ws.Cell(excelRow, 6).Value = row.StoppedAt.ToString("HH:mm");
            ws.Cell(excelRow, 7).Value = row.RestartedAt?.ToString("HH:mm") ?? string.Empty;
            ws.Cell(excelRow, 8).Value = row.Hours;
            ws.Cell(excelRow, 9).Value = remarks.Count;
            ws.Cell(excelRow, 10).Value = row.WorkDescription;
            ws.Cell(excelRow, 11).Value = remarkText;
            ws.Cell(excelRow, 11).Style.Alignment.WrapText = true;
            ws.Cell(excelRow, 11).Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        }

        ws.Columns().AdjustToContents(1, 40);
        ws.Column(11).Width = 60;

        await using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        var bytes = stream.ToArray();
        var fileName = start == end
            ? $"Анализ Остановок {start:dd.MM.yyyy}.xlsx"
            : $"Анализ Остановок {start:dd.MM.yyyy}-{end:dd.MM.yyyy}.xlsx";
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", fileName);
    }

    // ---------- Helpers ----------

    private async Task<(BrigadeStoppage? Entity, List<StoppageRemark>? NewRemarks, string? Error, string? ErrorCode)> BuildStoppageAsync(
        BrigadeStoppage? existing,
        SaveBrigadeStoppageRequest request,
        CancellationToken cancellationToken)
    {
        var brigadeUser = await users.Users.AsNoTracking().FirstOrDefaultAsync(
            x => x.Id == request.BrigadeUserId,
            cancellationToken);
        if (brigadeUser is null || !brigadeUser.IsActive)
        {
            return (null, null, "Выберите бригаду (активный пользователь с ролью «Бригада»).", "brigade_invalid");
        }

        // Участник рейтинга — строго роль Brigade (старые остановки с Department
        // правятся после смены роли пользователя на «Бригада»).
        if (!await users.IsInRoleAsync(brigadeUser, AppRoles.Brigade))
        {
            return (null, null, "Участник рейтинга должен иметь роль «Бригада».", "brigade_not_brigade");
        }

        // Снимок имени бригады вместе с номером: «Имя №номер».
        var brigadeName = DisplayOf(brigadeUser);

        // Мастер: из персонала этой бригады (снимок ФИО) либо свободный текст / название бригады.
        Guid? masterPersonId = null;
        string masterName;
        if (request.MasterPersonId is Guid mpid && mpid != Guid.Empty)
        {
            var person = await db.PersonnelPeople.AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == mpid && x.OwnerUserId == brigadeUser.Id, cancellationToken);
            if (person is null)
            {
                return (null, null, "Выбранный мастер не найден в персонале бригады.", "master_invalid");
            }

            // Неактивного можно оставить только если он уже был выбран в этой остановке.
            if (!person.IsActive && existing?.MasterPersonId != person.Id)
            {
                return (null, null, "Выбранный мастер неактивен.", "master_inactive");
            }

            masterPersonId = person.Id;
            masterName = person.FullName.Trim();
        }
        else
        {
            masterName = string.IsNullOrWhiteSpace(request.MasterName)
                ? brigadeName
                : request.MasterName.Trim();
        }

        // Работа: из справочника или новый текст → find-or-create в справочник.
        Guid? workItemId = null;
        var isWorkManual = false;
        string workDescription;
        if (!request.IsWorkManual && request.WorkItemId is Guid wid && wid != Guid.Empty)
        {
            var workItem = await db.StoppageWorkItems
                .FirstOrDefaultAsync(x => x.Id == wid, cancellationToken);
            if (workItem is null)
            {
                return (null, null, "Выбранная работа не найдена в справочнике.", "work_item_invalid");
            }

            if (!workItem.IsActive)
            {
                workItem.IsActive = true;
            }

            workItemId = workItem.Id;
            workDescription = workItem.Text.Trim();
        }
        else
        {
            workDescription = (request.WorkDescription ?? string.Empty).Trim();
            // Не создаём работу в справочнике, если текст всё равно не влезет в остановку.
            if (workDescription.Length > 500)
            {
                return (null, null, "Текст работы длиннее 500 символов.", "work_too_long");
            }

            if (workDescription.Length > 0)
            {
                var created = await CatalogLookup.FindOrCreateWorkAsync(db, workDescription, cancellationToken);
                workItemId = created.Id;
                workDescription = created.Text.Trim();
            }
        }

        // Колонка WorkDescription — varchar(500), текст справочника может быть длиннее.
        if (workDescription.Length > 500)
        {
            return (null, null, "Текст работы длиннее 500 символов.", "work_too_long");
        }

        // Кто остановил: подразделение (StoppedByUserId) + опционально сотрудник из его персонала.
        Guid? stoppedByPersonId = null;
        Guid? stoppedById = null;
        string stoppedByName;

        if (request.StoppedByUserId is Guid sid && sid != Guid.Empty)
        {
            var stopperDept = await users.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == sid, cancellationToken);
            if (stopperDept is null || !stopperDept.IsActive)
            {
                return (null, null, "Подразделение «кто остановил» не найдено.", "stopped_by_invalid");
            }

            // Department или Customer (заказчик тоже может остановить бригаду).
            var isDept = await users.IsInRoleAsync(stopperDept, AppRoles.Department);
            var isCustomer = await users.IsInRoleAsync(stopperDept, AppRoles.Customer);
            if (!isDept && !isCustomer)
            {
                return (null, null, "«Кто остановил» — подразделение или заказчик.", "stopped_by_not_org");
            }

            stoppedById = sid;

            if (request.StoppedByPersonId is Guid spid && spid != Guid.Empty)
            {
                var stopperPerson = await db.PersonnelPeople.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == spid && x.OwnerUserId == sid, cancellationToken);
                if (stopperPerson is null)
                {
                    return (null, null, "Сотрудник не найден в персонале выбранного подразделения.", "stopped_by_person_invalid");
                }

                if (!stopperPerson.IsActive && existing?.StoppedByPersonId != stopperPerson.Id)
                {
                    return (null, null, "Выбранный остановивший неактивен.", "stopped_by_person_inactive");
                }

                stoppedByPersonId = stopperPerson.Id;
                stoppedByName = stopperPerson.FullName.Trim();
            }
            else
            {
                // Только подразделение — снимок DisplayName или ручной текст (legacy).
                stoppedByName = string.IsNullOrWhiteSpace(request.StoppedByName)
                    ? DisplayOf(stopperDept, isBrigade: false)
                    : request.StoppedByName.Trim();
            }
        }
        else if (request.StoppedByPersonId is Guid spidOnly && spidOnly != Guid.Empty)
        {
            return (null, null, "Сначала выберите подразделение, которое остановило.", "stopped_by_dept_required");
        }
        else
        {
            // Подразделение и ФИО «кто остановил» можно не указывать.
            stoppedByName = (request.StoppedByName ?? string.Empty).Trim();
        }

        var notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        if (notes is { Length: > 2000 })
        {
            return (null, null, "Заметка длиннее 2000 символов.", "notes_too_long");
        }

        var builtRemarks = await BuildRemarksAsync(request.Remarks, cancellationToken);
        if (builtRemarks.Error is not null)
        {
            return (null, null, builtRemarks.Error, builtRemarks.ErrorCode);
        }

        var entity = existing ?? new BrigadeStoppage
        {
            Id = Guid.NewGuid(),
            CreatedAt = DateTimeOffset.UtcNow,
            CreatedByUserId = CurrentUserId()
        };

        entity.BrigadeUserId = brigadeUser.Id;
        entity.BrigadeName = brigadeName;
        entity.MasterName = masterName;
        entity.MasterPersonId = masterPersonId;
        entity.ReportDate = request.ReportDate;
        entity.StoppedByUserId = stoppedById;
        entity.StoppedByPersonId = stoppedByPersonId;
        entity.StoppedByName = stoppedByName;
        entity.StoppedAt = request.StoppedAt;
        entity.RestartedAt = request.RestartedAt;
        entity.Hours = BrigadeStoppageHours.Compute(request.StoppedAt, request.RestartedAt);
        entity.WorkDescription = workDescription;
        entity.WorkItemId = workItemId;
        entity.IsWorkManual = isWorkManual;
        entity.Notes = notes;
        entity.LastModifiedAt = DateTimeOffset.UtcNow;
        entity.LastModifiedByUserId = CurrentUserId();

        return (entity, builtRemarks.Items, null, null);
    }

    private async Task<(List<StoppageRemark>? Items, string? Error, string? ErrorCode)> BuildRemarksAsync(
        List<SaveStoppageRemarkRequest>? requestRemarks,
        CancellationToken cancellationToken)
    {
        var raw = requestRemarks ?? [];
        if (raw.Count == 0)
        {
            return (null, "Добавьте хотя бы один пункт акта.", "remarks_required");
        }

        // AsNoTracking-индекс: не тащим 6k сущностей в ChangeTracker на каждое сохранение.
        var index = await CatalogLookup.LoadActIndexAsync(db, cancellationToken);
        var result = new List<StoppageRemark>();
        var order = 0;
        var catalogDirty = false;

        foreach (var r in raw)
        {
            string text;
            string comment;
            Guid actItemId;

            if (!r.IsManual && r.ActItemId is Guid aid && aid != Guid.Empty)
            {
                if (!index.ById.TryGetValue(aid, out var lite))
                {
                    return (null, "Выбранный пункт акта не найден в справочнике.", "act_item_invalid");
                }

                if (!lite.IsActive)
                {
                    await CatalogLookup.EnsureActActiveAsync(db, lite, cancellationToken);
                    lite.IsActive = true;
                    catalogDirty = true;
                }

                text = lite.Text.Trim();
                comment = (r.Comment ?? string.Empty).Trim();
                if (comment.Length > 1000)
                {
                    return (null, "Поле «Комментарий» длиннее 1000 символов.", "field_too_long");
                }

                actItemId = lite.Id;
            }
            else
            {
                text = (r.Text ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                comment = (r.Comment ?? string.Empty).Trim();
                // До записи в справочник: иначе длинный пункт остаётся после ошибки.
                if (text.Length > 500)
                {
                    return (null, "Поле «Текст» длиннее 500 символов.", "field_too_long");
                }

                if (comment.Length > 1000)
                {
                    return (null, "Поле «Комментарий» длиннее 1000 символов.", "field_too_long");
                }
                var key = CatalogLookup.NormKey(text);
                if (!index.ByKey.TryGetValue(key, out var lite))
                {
                    index.MaxSortOrder++;
                    var act = new StoppageActItem
                    {
                        Id = Guid.NewGuid(),
                        Text = text,
                        IsActive = true,
                        SortOrder = index.MaxSortOrder,
                        CreatedAt = DateTimeOffset.UtcNow
                    };
                    db.StoppageActItems.Add(act);
                    lite = new CatalogLookup.ActCatalogLite
                    {
                        Id = act.Id,
                        Text = act.Text,
                        IsActive = true,
                        SortOrder = act.SortOrder
                    };
                    index.ById[act.Id] = lite;
                    index.ByKey[key] = lite;
                    catalogDirty = true;
                }
                else if (!lite.IsActive)
                {
                    await CatalogLookup.EnsureActActiveAsync(db, lite, cancellationToken);
                    lite.IsActive = true;
                    catalogDirty = true;
                }

                text = lite.Text.Trim();
                actItemId = lite.Id;
            }

            order++;
            result.Add(new StoppageRemark
            {
                Id = Guid.NewGuid(),
                ActItemId = actItemId,
                Text = text,
                Comment = comment,
                IsManual = false,
                IsResolved = r.IsResolved,
                ResolvedAt = r.IsResolved ? DateTimeOffset.UtcNow : null,
                SortOrder = order
            });
        }

        if (result.Count == 0)
        {
            return (null, "Добавьте хотя бы один пункт акта.", "remarks_required");
        }

        if (catalogDirty)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return (result, null, null);
    }

    private static string FormatRemarkForExcel(int index, StoppageRemark r)
    {
        var text = r.Text.Trim();
        if (!r.IsManual && !string.IsNullOrWhiteSpace(r.Comment))
        {
            return $"{index}. {text} ({r.Comment.Trim()})";
        }

        return $"{index}. {text}";
    }

    private static StoppageActItemResponse MapActItem(StoppageActItem x) => new()
    {
        Id = x.Id,
        Text = x.Text,
        IsActive = x.IsActive,
        SortOrder = x.SortOrder
    };

    private static StoppageWorkItemResponse MapWorkItem(StoppageWorkItem x) => new()
    {
        Id = x.Id,
        Text = x.Text,
        IsActive = x.IsActive,
        SortOrder = x.SortOrder
    };

    private static StoppageRemarkResponse MapRemark(StoppageRemark r) => new()
    {
        Id = r.Id,
        ActItemId = r.ActItemId,
        Text = r.Text,
        Comment = r.Comment,
        IsManual = r.IsManual,
        IsResolved = r.IsResolved,
        ResolvedAt = r.ResolvedAt,
        SortOrder = r.SortOrder
    };

    private static BrigadeStoppageListItemResponse MapListItem(
        BrigadeStoppage x,
        IReadOnlyDictionary<Guid, string>? liveBrigadeNames = null,
        IReadOnlyDictionary<Guid, PersonnelLive>? livePeople = null) => new()
    {
        Id = x.Id,
        ReportDate = x.ReportDate,
        BrigadeUserId = x.BrigadeUserId,
        BrigadeName = ResolveBrigadeDisplayName(x.BrigadeUserId, x.BrigadeName, liveBrigadeNames),
        MasterName = ResolvePersonName(x.MasterPersonId, x.MasterName, livePeople),
        MasterPersonId = x.MasterPersonId,
        StoppedByName = ResolvePersonName(x.StoppedByPersonId, x.StoppedByName, livePeople),
        StoppedByUserId = x.StoppedByUserId,
        StoppedByPersonId = x.StoppedByPersonId,
        StoppedAt = x.StoppedAt,
        RestartedAt = x.RestartedAt,
        Hours = x.Hours,
        WorkDescription = x.WorkDescription,
        WorkItemId = x.WorkItemId,
        IsWorkManual = x.IsWorkManual,
        Notes = x.Notes,
        RemarkCount = x.Remarks.Count,
        UnresolvedRemarkCount = x.Remarks.Count(r => !r.IsResolved)
    };

    private static BrigadeStoppageDetailResponse MapDetail(
        BrigadeStoppage x,
        IReadOnlyDictionary<Guid, string>? liveBrigadeNames = null,
        IReadOnlyDictionary<Guid, PersonnelLive>? livePeople = null)
    {
        var item = MapListItem(x, liveBrigadeNames, livePeople);
        return new BrigadeStoppageDetailResponse
        {
            Id = item.Id,
            ReportDate = item.ReportDate,
            BrigadeUserId = item.BrigadeUserId,
            BrigadeName = item.BrigadeName,
            MasterName = item.MasterName,
            MasterPersonId = item.MasterPersonId,
            StoppedByName = item.StoppedByName,
            StoppedByUserId = item.StoppedByUserId,
            StoppedByPersonId = item.StoppedByPersonId,
            StoppedAt = item.StoppedAt,
            RestartedAt = item.RestartedAt,
            Hours = item.Hours,
            WorkDescription = item.WorkDescription,
            WorkItemId = item.WorkItemId,
            IsWorkManual = item.IsWorkManual,
            Notes = item.Notes,
            RemarkCount = item.RemarkCount,
            UnresolvedRemarkCount = item.UnresolvedRemarkCount,
            Remarks = x.Remarks
                .OrderBy(r => r.SortOrder)
                .ThenBy(r => r.Text)
                .Select(MapRemark)
                .ToList()
        };
    }

    private sealed record PersonnelLive(string FullName, string? Position);

    /// <summary>Персонал бригад рейтинга (OwnerUserId = пользователь бригады); неактивных отсекает Resolve.</summary>
    private async Task<Dictionary<Guid, List<BrigadeMasterLookup.Person>>> LoadBrigadePersonnelAsync(
        IReadOnlyCollection<Guid> brigadeUserIds,
        CancellationToken cancellationToken)
    {
        if (brigadeUserIds.Count == 0)
        {
            return new Dictionary<Guid, List<BrigadeMasterLookup.Person>>();
        }

        var rows = await db.PersonnelPeople.AsNoTracking()
            .Where(x => brigadeUserIds.Contains(x.OwnerUserId))
            .Select(x => new { x.OwnerUserId, x.FullName, x.Position, x.IsActive })
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(x => x.OwnerUserId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(x => new BrigadeMasterLookup.Person(x.FullName, x.Position, x.IsActive)).ToList());
    }

    /// <summary>Снимки ФИО: сначала свежие остановки, затем проверки. Пустые пропускает Resolve.</summary>
    private static IEnumerable<string?> SnapshotMasterNames(
        List<BrigadeStoppage> stops,
        List<BrigadeInspection> insps)
    {
        foreach (var stop in stops.OrderByDescending(x => x.ReportDate).ThenByDescending(x => x.StoppedAt))
        {
            yield return stop.MasterName;
        }

        foreach (var insp in insps.OrderByDescending(x => x.ReportDate).ThenByDescending(x => x.SequenceNo))
        {
            yield return insp.MasterName;
        }
    }

    /// <summary>Живые ФИО/должности по PersonId; нет в справочнике → оставляем снимок.</summary>
    private async Task<Dictionary<Guid, PersonnelLive>> LoadPersonnelLiveAsync(
        IEnumerable<Guid?> personIds,
        CancellationToken cancellationToken)
    {
        var ids = personIds
            .Where(x => x is Guid g && g != Guid.Empty)
            .Select(x => x!.Value)
            .Distinct()
            .ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, PersonnelLive>();
        }

        var rows = await db.PersonnelPeople.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.FullName, x.Position })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            x => x.Id,
            x => new PersonnelLive(x.FullName, x.Position));
    }

    private static string ResolvePersonName(
        Guid? personId,
        string snapshot,
        IReadOnlyDictionary<Guid, PersonnelLive>? livePeople)
    {
        if (personId is Guid id
            && livePeople is not null
            && livePeople.TryGetValue(id, out var live)
            && !string.IsNullOrWhiteSpace(live.FullName))
        {
            return live.FullName.Trim();
        }

        return snapshot;
    }

    /// <summary>Актуальные «Имя №N» по BrigadeUserId (снимок в БД мог быть без номера).</summary>
    private async Task<Dictionary<Guid, string?>> LoadBrigadeWorkshopsAsync(
        IEnumerable<Guid> brigadeUserIds,
        CancellationToken cancellationToken)
    {
        var ids = brigadeUserIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string?>();
        }

        return await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.BrigadeWorkshop, cancellationToken);
    }

    private async Task<Dictionary<Guid, string>> LoadBrigadeDisplayNamesAsync(
        IEnumerable<Guid> brigadeUserIds,
        CancellationToken cancellationToken)
    {
        var ids = brigadeUserIds.Distinct().ToList();
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }

        var rows = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.UserName, u.BrigadeNumber })
            .ToListAsync(cancellationToken);

        return rows.ToDictionary(
            x => x.Id,
            x => UserDisplay.Format(x.DisplayName, x.UserName, x.BrigadeNumber));
    }

    private static string ResolveBrigadeDisplayName(
        Guid brigadeUserId,
        string snapshot,
        IReadOnlyDictionary<Guid, string>? liveBrigadeNames)
    {
        if (liveBrigadeNames is not null
            && liveBrigadeNames.TryGetValue(brigadeUserId, out var live)
            && !string.IsNullOrWhiteSpace(live))
        {
            return live;
        }

        return snapshot;
    }

    private IQueryable<BrigadeStoppage> ScopeStoppages(IQueryable<BrigadeStoppage> q, bool seeAll)
    {
        if (seeAll)
        {
            return q;
        }

        var uid = CurrentUserId();
        return q.Where(x => x.BrigadeUserId == uid);
    }

    private (DateOnly Start, DateOnly End) ResolvePeriod(DateOnly? from, DateOnly? to)
    {
        var today = time.GetToday();
        var end = to ?? today;
        var start = from ?? new DateOnly(end.Year, end.Month, 1);
        if (start > end)
        {
            (start, end) = (end, start);
        }

        return (start, end);
    }

    /// <summary>Пресеты как на Сводке; from/to без period → custom. «Сегодня» — AppTimeZone.</summary>
    private (string Period, DateOnly Start, DateOnly End) ResolveDashboardPeriod(
        string? period,
        DateOnly? from,
        DateOnly? to,
        int? year,
        int? month)
    {
        var today = time.GetToday();
        var key = (period ?? string.Empty).Trim().ToLowerInvariant();

        if (key is "today" or "month" or "year")
        {
            return key switch
            {
                "today" => ("today", today, today),
                "year" => (
                    "year",
                    new DateOnly(year is >= 2000 and <= 2100 ? year.Value : today.Year, 1, 1),
                    new DateOnly(year is >= 2000 and <= 2100 ? year.Value : today.Year, 12, 31)),
                _ => ResolveMonthPreset(today, year, month)
            };
        }

        // Явные даты без пресета — произвольный период.
        if (from is not null || to is not null)
        {
            var (start, end) = ResolvePeriod(from, to);
            return ("custom", start, end);
        }

        return ResolveMonthPreset(today, year, month);
    }

    private static (string Period, DateOnly Start, DateOnly End) ResolveMonthPreset(
        DateOnly today,
        int? year,
        int? month)
    {
        var y = year is >= 2000 and <= 2100 ? year.Value : today.Year;
        var m = month is >= 1 and <= 12 ? month.Value : today.Month;
        var start = new DateOnly(y, m, 1);
        var end = start.AddMonths(1).AddDays(-1);
        if (y == today.Year && m == today.Month && end > today)
        {
            end = today;
        }

        return ("month", start, end);
    }

    private static (DateOnly Start, DateOnly End) PreviousPeriodBounds(
        string period,
        DateOnly start,
        DateOnly end)
    {
        if (period == "today")
        {
            return (start.AddDays(-1), start.AddDays(-1));
        }

        if (period == "month")
        {
            var prevStart = start.AddMonths(-1);
            return (prevStart, prevStart.AddMonths(1).AddDays(-1));
        }

        if (period == "year")
        {
            return (new DateOnly(start.Year - 1, 1, 1), new DateOnly(start.Year - 1, 12, 31));
        }

        var days = end.DayNumber - start.DayNumber + 1;
        var prevEnd = start.AddDays(-1);
        return (prevEnd.AddDays(-(days - 1)), prevEnd);
    }

    private static decimal Percent(int part, int total) =>
        total <= 0 ? 0m : Math.Round(part * 100m / total, 1);

    private static decimal AverageHours(List<BrigadeStoppage> rows)
    {
        var withRestart = rows.Where(x => x.RestartedAt is not null).ToList();
        if (withRestart.Count == 0)
        {
            return 0m;
        }

        return Math.Round(withRestart.Average(x => x.Hours), 2);
    }

    private static List<BrigadeDailyTrendPointResponse> BuildDailyTrend(
        string period,
        DateOnly start,
        DateOnly end,
        List<BrigadeStoppage> rows,
        List<BrigadeInspection> inspections,
        List<SupervisorVisit> svVisits)
    {
        if (period == "year")
        {
            var byMonth = rows.GroupBy(x => new DateOnly(x.ReportDate.Year, x.ReportDate.Month, 1))
                .ToDictionary(g => g.Key, g => g.ToList());
            // Проверки — ReportDate, сводка СВ — VisitDate; в годовом ряду те же месячные бакеты.
            var inspByMonth = inspections.GroupBy(x => new DateOnly(x.ReportDate.Year, x.ReportDate.Month, 1))
                .ToDictionary(g => g.Key, g => g.ToList());
            var svByMonth = svVisits.GroupBy(x => new DateOnly(x.VisitDate.Year, x.VisitDate.Month, 1))
                .ToDictionary(g => g.Key, g => g.ToList());
            var points = new List<BrigadeDailyTrendPointResponse>();
            for (var m = 1; m <= 12; m++)
            {
                var monthStart = new DateOnly(start.Year, m, 1);
                if (monthStart > end)
                {
                    break;
                }

                byMonth.TryGetValue(monthStart, out var bucket);
                bucket ??= [];
                inspByMonth.TryGetValue(monthStart, out var inspBucket);
                inspBucket ??= [];
                svByMonth.TryGetValue(monthStart, out var svBucket);
                svBucket ??= [];
                points.Add(TrendPoint(monthStart, monthStart.ToString("MM"), bucket, inspBucket, svBucket));
            }

            return points;
        }

        var byDay = rows.GroupBy(x => x.ReportDate).ToDictionary(g => g.Key, g => g.ToList());
        var inspByDay = inspections.GroupBy(x => x.ReportDate).ToDictionary(g => g.Key, g => g.ToList());
        var svByDay = svVisits.GroupBy(x => x.VisitDate).ToDictionary(g => g.Key, g => g.ToList());
        var daily = new List<BrigadeDailyTrendPointResponse>();
        for (var day = start; day <= end; day = day.AddDays(1))
        {
            byDay.TryGetValue(day, out var bucket);
            bucket ??= [];
            inspByDay.TryGetValue(day, out var inspBucket);
            inspBucket ??= [];
            svByDay.TryGetValue(day, out var svBucket);
            svBucket ??= [];
            var dense = period is "month" || (end.DayNumber - start.DayNumber) > 14;
            daily.Add(TrendPoint(day, dense ? day.Day.ToString() : day.ToString("dd.MM"), bucket, inspBucket, svBucket));
        }

        return daily;
    }

    /// <summary>
    /// Точка ряда: остановки/часы только из остановок; ClaimCount — все источники нарушений в бакете.
    /// </summary>
    private static BrigadeDailyTrendPointResponse TrendPoint(
        DateOnly date,
        string label,
        List<BrigadeStoppage> stops,
        List<BrigadeInspection> inspections,
        List<SupervisorVisit> svVisits)
    {
        var remarks = stops.SelectMany(x => x.Remarks).ToList();
        var claimCount = remarks.Count
            + inspections.Sum(x => x.Remarks.Count)
            + svVisits.Sum(x => x.Violations.Count);
        return new BrigadeDailyTrendPointResponse
        {
            Date = date,
            Label = label,
            StoppageCount = stops.Count,
            Hours = stops.Sum(x => x.Hours),
            RemarkCount = remarks.Count,
            UnresolvedRemarkCount = remarks.Count(r => !r.IsResolved),
            ClaimCount = claimCount
        };
    }

    private static void WriteCatalogSheet(
        XLWorkbook workbook,
        string sheetName,
        IEnumerable<(int SortOrder, string Text, bool IsActive)> rows)
    {
        var ws = workbook.Worksheets.Add(sheetName);
        ws.Cell(1, 1).Value = "№";
        ws.Cell(1, 2).Value = "Текст";
        ws.Cell(1, 3).Value = "Активен";
        ws.Range(1, 1, 1, 3).Style.Font.Bold = true;

        var excelRow = 2;
        foreach (var row in rows)
        {
            ws.Cell(excelRow, 1).Value = row.SortOrder;
            ws.Cell(excelRow, 2).Value = row.Text;
            ws.Cell(excelRow, 3).Value = row.IsActive ? "Да" : "Нет";
            excelRow++;
        }

        ws.Columns().AdjustToContents(1, 60);
    }

    /// <summary>Wipe через ExecuteDelete + одна запись в журнал (без N тысяч Deleted).</summary>
    private async Task<ActionResult<ClearBrigadeCatalogResponse>> ClearCatalogAsync<TEntity>(
        ClearBrigadeCatalogRequest? request,
        DbSet<TEntity> set,
        string entityType,
        string summaryPrefix,
        string entityUrl,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        if (!string.Equals(request?.Confirmation?.Trim(), CatalogClearConfirmationWord, StringComparison.Ordinal))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CatalogClearConfirmRequired));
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

        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive)
        {
            return Forbid();
        }

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            return BadRequest(ApiErrors.FromCode(ApiErrorCodes.CurrentPasswordInvalid));
        }

        var deleted = await set.ExecuteDeleteAsync(cancellationToken);

        var displayName = string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName! : user.DisplayName;
        db.AuditLogEntries.Add(new AuditLogEntry
        {
            Id = Guid.NewGuid(),
            OccurredAtUtc = DateTime.UtcNow,
            UserId = user.Id,
            UserDisplayName = displayName,
            Action = AuditActions.Cleared,
            EntityType = entityType,
            EntityId = Guid.Empty,
            Summary = $"{summaryPrefix} (удалено: {deleted})",
            EntityUrl = entityUrl
        });
        await db.SaveChangesAsync(cancellationToken);

        return Ok(new ClearBrigadeCatalogResponse { Deleted = deleted });
    }

    /// <summary>Считает, сколько строк справочника добавится, без записи.</summary>
    private async Task<ActionResult<CatalogLinesImportAnalyzeResponse>> AnalyzeCatalogLinesAsync(
        IFormFile? file,
        IQueryable<string> existingTexts,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return BadRequest(new { error = "catalog_import_empty", message = "Выберите файл." });
        }

        List<string> lines;
        try
        {
            await using var stream = file.OpenReadStream();
            lines = CatalogLinesImportHelper.Parse(stream, file.FileName);
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(new { error = ex.Code, message = ex.Message });
        }

        if (lines.Count == 0)
        {
            return BadRequest(new { error = "catalog_import_no_data", message = "В файле нет строк для импорта." });
        }

        var existing = await existingTexts.ToListAsync(cancellationToken);
        var known = existing
            .Select(CatalogLinesImportHelper.NormKey)
            .ToHashSet(StringComparer.Ordinal);

        var skipped = 0;
        var wouldImport = 0;
        foreach (var text in lines)
        {
            var key = CatalogLinesImportHelper.NormKey(text);
            if (!known.Add(key))
            {
                skipped++;
                continue;
            }

            wouldImport++;
        }

        return Ok(new CatalogLinesImportAnalyzeResponse
        {
            Parsed = lines.Count,
            WouldImport = wouldImport,
            SkippedDuplicates = skipped
        });
    }

    private async Task<bool> CanViewAsync(CancellationToken cancellationToken)
    {
        if (IsStaff())
        {
            return true;
        }

        if (!IsMatrixRole())
        {
            return false;
        }

        var user = await users.GetUserAsync(User);
        return user is { IsActive: true }
            && (user.CanViewBrigadeRating || user.CanOperateBrigadeRating);
    }

    private async Task<bool> CanOperateAsync(CancellationToken cancellationToken)
    {
        if (IsStaff())
        {
            return true;
        }

        if (!IsMatrixRole())
        {
            return false;
        }

        var user = await users.GetUserAsync(User);
        return user is { IsActive: true, CanOperateBrigadeRating: true };
    }

    /// <summary>Department / Customer / Brigade — роли, которым права рейтинга выдаются матрицей.</summary>
    private bool IsMatrixRole() =>
        AppRoles.SwitchableRoles.Any(User.IsInRole);

    /// <summary>UserManager шарит DbContext — иначе SaveChanges может UPDATE AspNetUsers по stale ConcurrencyStamp.</summary>
    private void DetachTrackedUsers()
    {
        foreach (var entry in db.ChangeTracker.Entries<ApplicationUser>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private bool IsStaff() =>
        User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);

    private Guid? CurrentUserId()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    /// <summary>
    /// Имя для списков/снимков. По умолчанию считаем пользователя бригадой (все участники рейтинга
    /// в роли Brigade) и добавляем « №номер»; для «кто остановил» (Department) передаём isBrigade: false.
    /// </summary>
    private static string DisplayOf(ApplicationUser u, bool isBrigade = true) =>
        isBrigade ? UserDisplay.Format(u) : UserDisplay.FormatUserDisplay(u, isBrigade: false);
}
