using ClosedXML.Excel;
using Crown.Contracts.BrigadeRating;
using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Domain.Entities;
using Crown.Infrastructure.Api;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Import;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Time;
using CatalogLookup = Crown.Infrastructure.Import.CatalogTextLookup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Crown.Features.BrigadeRating;

/// <summary>
/// Сводка супервайзера (визит + нарушения). Права как у рейтинга:
/// чтение — CanView|CanOperate, запись — CanOperate.
/// </summary>
[ApiController]
[Route("api/brigade-rating/supervisor-summary")]
[Authorize]
public sealed class SupervisorSummaryController(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    AppTimeZone time,
    SupervisorSummaryImportService importService) : ControllerBase
{
    private static readonly string[] ExportHeaders =
    [
        "№ скважины",
        "Месторождение",
        "Цех",
        "Предприятие",
        "Бригада",
        "Шифр ремонта",
        "Вид работ",
        "Работа бригады на время проверки",
        "Дата посещения",
        "Время начала",
        "Время окончания",
        "Супервайзер",
        "Вид нарушения",
        "Описание",
        "Принятые меры",
        "Остановка работ, ч",
        "Размер штрафа, ч",
        "Предложения по устранению",
        "Примечание"
    ];

    // ---------- Import / Export ----------

    [HttpPost("import/preview")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(SpreadsheetImportFileHelper.MaxFileBytes + 1024 * 1024)]
    public async Task<ActionResult<SpreadsheetImportPreviewResponse>> PreviewImport(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync())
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
            return Ok(importService.Preview(buffer.ToArray(), file.FileName));
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("import/analyze")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<ActionResult<SupervisorSummaryImportAnalyzeResponse>> AnalyzeImport(
        [FromBody] SupervisorSummaryImportCommitRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync())
        {
            return Forbid();
        }

        try
        {
            return Ok(await importService.AnalyzeAsync(request, cancellationToken));
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpPost("import/commit")]
    [RequestSizeLimit(8 * 1024 * 1024)]
    public async Task<ActionResult<SpreadsheetImportCommitResponse>> CommitImport(
        [FromBody] SupervisorSummaryImportCommitRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync())
        {
            return Forbid();
        }

        try
        {
            return Ok(await importService.CommitAsync(request, cancellationToken));
        }
        catch (SpreadsheetImportException ex)
        {
            return BadRequest(ApiErrors.FromCode(ex.Code));
        }
    }

    [HttpGet("export.xlsx")]
    public async Task<IActionResult> ExportXlsx(
        [FromQuery] DateOnly? from = null,
        [FromQuery] DateOnly? to = null,
        [FromQuery] Guid? brigadeUserId = null,
        [FromQuery] string? workshop = null,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync())
        {
            return Forbid();
        }

        var (start, end) = ResolveFromTo(from, to);
        var exportQuery = db.SupervisorVisits.AsNoTracking()
            .Include(x => x.Violations)
            .Where(x => x.VisitDate >= start && x.VisitDate <= end);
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
            .OrderBy(x => x.VisitDate)
            .ThenBy(x => x.BrigadeName)
            .ThenBy(x => x.WellNumber)
            .ToListAsync(cancellationToken);

        using var workbook = new XLWorkbook();
        var ws = workbook.Worksheets.Add("Сводка супервайзера");
        for (var i = 0; i < ExportHeaders.Length; i++)
        {
            ws.Cell(1, i + 1).Value = ExportHeaders[i];
        }

        ws.Range(1, 1, 1, ExportHeaders.Length).Style.Font.Bold = true;

        var excelRow = 2;
        foreach (var visit in rows)
        {
            var violations = visit.Violations.OrderBy(v => v.SortOrder).ThenBy(v => v.Id).ToList();
            if (violations.Count == 0)
            {
                WriteExportRow(ws, excelRow++, visit, null);
                continue;
            }

            foreach (var v in violations)
            {
                WriteExportRow(ws, excelRow++, visit, v);
            }
        }

        ws.Columns().AdjustToContents(1, 60);

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        stream.Position = 0;
        var fileName = $"Сводка супервайзера {start:yyyy-MM-dd}_{end:yyyy-MM-dd}.xlsx";
        return File(
            stream.ToArray(),
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            fileName);
    }

    // ---------- CRUD ----------

    [HttpGet]
    public async Task<ActionResult<SupervisorVisitsPageResponse>> List(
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
        if (!await CanViewAsync())
        {
            return Forbid();
        }

        var (periodKey, start, end) = ResolveListPeriod(period, from, to, year, month);
        var (normalizedSkip, normalizedTake) = QueryPagingExtensions.NormalizePaging(skip, take);

        var earliest = await db.SupervisorVisits.AsNoTracking()
            .MinAsync(x => (DateOnly?)x.VisitDate, cancellationToken);
        var earliestYear = earliest?.Year ?? time.GetToday().Year;

        var query = db.SupervisorVisits.AsNoTracking()
            .Include(x => x.Violations)
            .Where(x => x.VisitDate >= start && x.VisitDate <= end);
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
            .OrderByDescending(x => x.VisitDate)
            .ThenByDescending(x => x.StartedAt)
            .ThenByDescending(x => x.Id)
            .Skip(normalizedSkip)
            .Take(normalizedTake + 1)
            .ToListAsync(cancellationToken);

        var hasMore = rows.Count > normalizedTake;
        if (hasMore)
        {
            rows.RemoveAt(rows.Count - 1);
        }

        return Ok(new SupervisorVisitsPageResponse
        {
            Items = rows.Select(MapListItem).ToList(),
            HasMore = hasMore,
            Period = periodKey,
            PeriodStart = start,
            PeriodEnd = end,
            EarliestYear = earliestYear
        });
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SupervisorVisitDetailResponse>> Get(
        Guid id,
        CancellationToken cancellationToken)
    {
        if (!await CanViewAsync())
        {
            return Forbid();
        }

        var entity = await db.SupervisorVisits.AsNoTracking()
            .Include(x => x.Violations)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
        {
            return NotFound();
        }

        return Ok(MapDetail(entity));
    }

    [HttpPost]
    public async Task<ActionResult<SupervisorVisitDetailResponse>> Create(
        [FromBody] SaveSupervisorVisitRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync())
        {
            return Forbid();
        }

        var validation = await ValidateAsync(request, cancellationToken);
        if (validation.Error is not null)
        {
            return validation.Error;
        }

        DetachTrackedUsers();
        var now = DateTimeOffset.UtcNow;
        var visit = new SupervisorVisit
        {
            Id = Guid.NewGuid(),
            BrigadeUserId = validation.Brigade!.Id,
            BrigadeName = UserDisplay.FormatBrigadeDisplay(validation.Brigade),
            BrigadeNumberSnapshot = validation.Brigade.BrigadeNumber?.Trim() ?? string.Empty,
            WellNumber = CleanRequired(request.WellNumber, 100)!,
            OilField = Clean(request.OilField, 200),
            Workshop = Clean(request.Workshop, 200),
            Enterprise = Clean(request.Enterprise, 300),
            Contractor = null,
            RepairCode = Clean(request.RepairCode, 100),
            WorkType = Clean(request.WorkType, 500),
            WorkDuringVisit = Clean(request.WorkDuringVisit, 2000),
            VisitDate = request.VisitDate,
            StartedAt = request.StartedAt,
            EndedAt = request.EndedAt,
            SupervisorName = CleanRequired(request.SupervisorName, 200) ?? string.Empty,
            CreatedAt = now
        };

        // Нарушения необязательны: визит без пунктов всё равно учитывается в рейтинге.
        await ApplyViolationsAsync(visit, request.Violations, cancellationToken);
        db.SupervisorVisits.Add(visit);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(MapDetail(visit));
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<SupervisorVisitDetailResponse>> Update(
        Guid id,
        [FromBody] SaveSupervisorVisitRequest request,
        CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync())
        {
            return Forbid();
        }

        var visit = await db.SupervisorVisits
            .Include(x => x.Violations)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (visit is null)
        {
            return NotFound();
        }

        var validation = await ValidateAsync(request, cancellationToken);
        if (validation.Error is not null)
        {
            return validation.Error;
        }

        DetachTrackedUsers();
        visit.BrigadeUserId = validation.Brigade!.Id;
        visit.BrigadeName = UserDisplay.FormatBrigadeDisplay(validation.Brigade);
        visit.BrigadeNumberSnapshot = validation.Brigade.BrigadeNumber?.Trim() ?? string.Empty;
        visit.WellNumber = CleanRequired(request.WellNumber, 100)!;
        visit.OilField = Clean(request.OilField, 200);
        visit.Workshop = Clean(request.Workshop, 200);
        visit.Enterprise = Clean(request.Enterprise, 300);
        visit.Contractor = null;
        visit.RepairCode = Clean(request.RepairCode, 100);
        visit.WorkType = Clean(request.WorkType, 500);
        visit.WorkDuringVisit = Clean(request.WorkDuringVisit, 2000);
        visit.VisitDate = request.VisitDate;
        visit.StartedAt = request.StartedAt;
        visit.EndedAt = request.EndedAt;
        visit.SupervisorName = CleanRequired(request.SupervisorName, 200) ?? string.Empty;
        visit.UpdatedAt = DateTimeOffset.UtcNow;

        db.SupervisorViolations.RemoveRange(visit.Violations);
        visit.Violations.Clear();
        // Пустой список — визит остаётся «без нарушений», запись не удаляем.
        await ApplyViolationsAsync(visit, request.Violations, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        return Ok(MapDetail(visit));
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        if (!await CanOperateAsync())
        {
            return Forbid();
        }

        var visit = await db.SupervisorVisits
            .Include(x => x.Violations)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (visit is null)
        {
            return NotFound();
        }

        db.SupervisorVisits.Remove(visit);
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    // ---------- Mapping / validation ----------

    private async Task<(ApplicationUser? Brigade, ActionResult? Error)> ValidateAsync(
        SaveSupervisorVisitRequest request,
        CancellationToken cancellationToken)
    {
        if (request.BrigadeUserId == Guid.Empty)
        {
            return (null, BadRequest(new { error = "brigade_required", message = "Выберите бригаду." }));
        }

        if (string.IsNullOrWhiteSpace(request.WellNumber))
        {
            return (null, BadRequest(new { error = "well_required", message = "Укажите скважину." }));
        }

        if (request.VisitDate == default)
        {
            return (null, BadRequest(new { error = "date_required", message = "Укажите дату посещения." }));
        }

        if (string.IsNullOrWhiteSpace(request.SupervisorName))
        {
            return (null, BadRequest(new { error = "supervisor_required", message = "Укажите супервайзера." }));
        }

        var brigade = await users.FindByIdAsync(request.BrigadeUserId.ToString());
        if (brigade is null || !brigade.IsActive)
        {
            return (null, BadRequest(new { error = "brigade_unknown", message = "Бригада не найдена." }));
        }

        if (!await users.IsInRoleAsync(brigade, AppRoles.Brigade))
        {
            return (null, BadRequest(new { error = "brigade_unknown", message = "Пользователь не в роли бригады." }));
        }

        return (brigade, null);
    }

    private async Task ApplyViolationsAsync(
        SupervisorVisit visit,
        List<SaveSupervisorViolationRequest>? items,
        CancellationToken cancellationToken)
    {
        var raw = items ?? [];
        // Нарушения необязательны: визит без пунктов всё равно сохраняется.
        if (raw.Count == 0)
        {
            return;
        }

        var order = 0;
        foreach (var item in raw)
        {
            var typeText = CleanRequired(item.ViolationTypeText, 2000);
            Guid? actItemId = null;
            var isManual = item.IsManual;

            if (item.ActItemId is Guid aid && aid != Guid.Empty && !item.IsManual)
            {
                var act = await db.StoppageActItems.AsNoTracking()
                    .FirstOrDefaultAsync(x => x.Id == aid, cancellationToken);
                if (act is not null)
                {
                    actItemId = act.Id;
                    typeText = act.Text;
                    isManual = false;
                }
            }
            else if (!string.IsNullOrWhiteSpace(item.ViolationTypeText) && !item.IsManual)
            {
                var act = await CatalogLookup.FindOrCreateActAsync(db, item.ViolationTypeText!, cancellationToken);
                actItemId = act.Id;
                typeText = act.Text;
                isManual = false;
            }

            if (string.IsNullOrWhiteSpace(typeText)
                && string.IsNullOrWhiteSpace(item.Description)
                && string.IsNullOrWhiteSpace(item.MeasuresTaken)
                && item.StopHours == 0
                && item.PenaltyHours == 0
                && string.IsNullOrWhiteSpace(item.FixProposal)
                && string.IsNullOrWhiteSpace(item.Note))
            {
                continue;
            }

            var violation = new SupervisorViolation
            {
                Id = Guid.NewGuid(),
                VisitId = visit.Id,
                ActItemId = actItemId,
                ViolationTypeText = typeText ?? "—",
                IsManual = isManual || actItemId is null,
                Description = Clean(item.Description, 4000),
                MeasuresTaken = Clean(item.MeasuresTaken, 500),
                StopHours = item.StopHours < 0 ? 0 : item.StopHours,
                PenaltyHours = item.PenaltyHours < 0 ? 0 : item.PenaltyHours,
                FixProposal = Clean(item.FixProposal, 2000),
                Note = Clean(item.Note, 2000),
                SortOrder = order++
            };
            visit.Violations.Add(violation);
            // Guid задаём сами: на Update EF иначе считает новую строку существующей и шлёт UPDATE.
            MarkViolationAdded(violation);
        }
    }

    /// <summary>Новое нарушение всегда INSERT, даже если ключ уже проставлен.</summary>
    private void MarkViolationAdded(SupervisorViolation violation)
    {
        var entry = db.Entry(violation);
        if (entry.State == EntityState.Detached)
        {
            db.SupervisorViolations.Add(violation);
        }
        else if (entry.State != EntityState.Added)
        {
            entry.State = EntityState.Added;
        }
    }

    private static SupervisorVisitListItemResponse MapListItem(SupervisorVisit x) =>
        new()
        {
            Id = x.Id,
            BrigadeUserId = x.BrigadeUserId,
            BrigadeName = x.BrigadeName,
            BrigadeNumber = x.BrigadeNumberSnapshot,
            WellNumber = x.WellNumber,
            OilField = x.OilField,
            Workshop = x.Workshop,
            Enterprise = x.Enterprise,
            RepairCode = x.RepairCode,
            WorkType = x.WorkType,
            WorkDuringVisit = x.WorkDuringVisit,
            VisitDate = x.VisitDate,
            StartedAt = x.StartedAt,
            EndedAt = x.EndedAt,
            SupervisorName = x.SupervisorName,
            ViolationCount = x.Violations.Count,
            TotalStopHours = x.Violations.Sum(v => v.StopHours),
            TotalPenaltyHours = x.Violations.Sum(v => v.PenaltyHours),
            CreatedAt = x.CreatedAt,
            UpdatedAt = x.UpdatedAt
        };

    private static SupervisorVisitDetailResponse MapDetail(SupervisorVisit x)
    {
        var list = MapListItem(x);
        return new SupervisorVisitDetailResponse
        {
            Id = list.Id,
            BrigadeUserId = list.BrigadeUserId,
            BrigadeName = list.BrigadeName,
            BrigadeNumber = list.BrigadeNumber,
            WellNumber = list.WellNumber,
            OilField = list.OilField,
            Workshop = list.Workshop,
            Enterprise = list.Enterprise,
            RepairCode = list.RepairCode,
            WorkType = list.WorkType,
            WorkDuringVisit = list.WorkDuringVisit,
            VisitDate = list.VisitDate,
            StartedAt = list.StartedAt,
            EndedAt = list.EndedAt,
            SupervisorName = list.SupervisorName,
            ViolationCount = list.ViolationCount,
            TotalStopHours = list.TotalStopHours,
            TotalPenaltyHours = list.TotalPenaltyHours,
            CreatedAt = list.CreatedAt,
            UpdatedAt = list.UpdatedAt,
            Violations = x.Violations
                .OrderBy(v => v.SortOrder)
                .ThenBy(v => v.Id)
                .Select(v => new SupervisorViolationResponse
                {
                    Id = v.Id,
                    ActItemId = v.ActItemId,
                    ViolationTypeText = v.ViolationTypeText,
                    IsManual = v.IsManual,
                    Description = v.Description,
                    MeasuresTaken = v.MeasuresTaken,
                    StopHours = v.StopHours,
                    PenaltyHours = v.PenaltyHours,
                    FixProposal = v.FixProposal,
                    Note = v.Note,
                    SortOrder = v.SortOrder
                })
                .ToList()
        };
    }

    private static void WriteExportRow(IXLWorksheet ws, int row, SupervisorVisit visit, SupervisorViolation? v)
    {
        ws.Cell(row, 1).Value = visit.WellNumber;
        ws.Cell(row, 2).Value = visit.OilField;
        ws.Cell(row, 3).Value = visit.Workshop;
        ws.Cell(row, 4).Value = visit.Enterprise;
        ws.Cell(row, 5).Value = string.IsNullOrWhiteSpace(visit.BrigadeNumberSnapshot)
            ? visit.BrigadeName
            : visit.BrigadeNumberSnapshot;
        ws.Cell(row, 6).Value = visit.RepairCode;
        ws.Cell(row, 7).Value = visit.WorkType;
        ws.Cell(row, 8).Value = visit.WorkDuringVisit;
        ws.Cell(row, 9).Value = visit.VisitDate.ToString("dd.MM.yyyy");
        ws.Cell(row, 10).Value = visit.StartedAt?.ToString("HH:mm");
        ws.Cell(row, 11).Value = visit.EndedAt?.ToString("HH:mm");
        ws.Cell(row, 12).Value = visit.SupervisorName;
        ws.Cell(row, 13).Value = v?.ViolationTypeText;
        ws.Cell(row, 14).Value = v?.Description;
        ws.Cell(row, 15).Value = v?.MeasuresTaken;
        if (v is not null)
        {
            ws.Cell(row, 16).Value = v.StopHours;
            ws.Cell(row, 17).Value = v.PenaltyHours;
        }

        ws.Cell(row, 18).Value = v?.FixProposal;
        ws.Cell(row, 19).Value = v?.Note;
    }

    private (string Period, DateOnly Start, DateOnly End) ResolveListPeriod(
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

        if (from is not null || to is not null)
        {
            var (start, end) = ResolveFromTo(from, to);
            return ("custom", start, end);
        }

        return ResolveMonthPreset(today, year, month);
    }

    private (DateOnly Start, DateOnly End) ResolveFromTo(DateOnly? from, DateOnly? to)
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

    private static string? Clean(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var t = value.Trim();
        return t.Length <= maxLen ? t : t[..maxLen];
    }

    private static string? CleanRequired(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var t = value.Trim();
        return t.Length <= maxLen ? t : t[..maxLen];
    }

    private void DetachTrackedUsers()
    {
        foreach (var entry in db.ChangeTracker.Entries<ApplicationUser>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    private async Task<bool> CanViewAsync()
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

    private async Task<bool> CanOperateAsync()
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

    private bool IsMatrixRole() =>
        AppRoles.SwitchableRoles.Any(User.IsInRole);

    private bool IsStaff() =>
        User.IsInRole(AppRoles.Administrator) || User.IsInRole(AppRoles.Dispatcher);
}
