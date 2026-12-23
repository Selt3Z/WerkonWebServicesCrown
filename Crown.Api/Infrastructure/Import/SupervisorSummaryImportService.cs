using System.Text.RegularExpressions;
using ClosedXML.Excel;
using Crown.Contracts.BrigadeRating;
using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Domain.Entities;
using Crown.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Crown.Infrastructure.Import;

/// <summary>
/// Импорт «Сводка супервайзера»: строки группируются в визит
/// (скважина+бригада+дата+времена+супервайзер); «Вид нарушения» → find-or-create в пунктах акта.
/// Нарушения необязательны: пустая ячейка / несмапленный столбец — визит без пунктов.
/// </summary>
public sealed class SupervisorSummaryImportService(
    AppDbContext db,
    BrigadeStoppageImportService stoppageImport)
{
    private const string RowErrorDateRequired = "date_required";
    private const string RowErrorDateInvalid = "date_invalid";
    private const string RowErrorBrigadeRequired = "brigade_required";
    private const string RowErrorBrigadeUnknown = "brigade_unknown";
    private const string RowErrorWellRequired = "well_required";
    private const string RowErrorStartedAtInvalid = "started_at_invalid";
    private const string RowErrorEndedAtInvalid = "ended_at_invalid";
    private const string RowErrorHoursInvalid = "hours_invalid";
    private const string RowErrorDuplicate = "duplicate";

    public SpreadsheetImportPreviewResponse Preview(byte[] data, string? fileName)
    {
        SpreadsheetImportFileHelper.ValidateFile(data, fileName);

        using var workbook = SpreadsheetImportFileHelper.OpenWorkbook(data);
        var sheet = workbook.Worksheets.First();
        var (lastRow, lastColumn) = SpreadsheetImportFileHelper.GetUsedBounds(sheet);
        var headerRow = DetectHeaderRow(sheet, lastRow, lastColumn);

        var response = new SpreadsheetImportPreviewResponse();
        for (var column = 1; column <= lastColumn; column++)
        {
            response.Headers.Add(
                SpreadsheetImportFileHelper.ReadCell(sheet, headerRow, column, SpreadsheetImportFileHelper.MaxCellPreviewLength));
        }

        for (var row = headerRow + 1; row <= lastRow; row++)
        {
            var values = new List<string>(lastColumn);
            for (var column = 1; column <= lastColumn; column++)
            {
                values.Add(SpreadsheetImportFileHelper.ReadCell(
                    sheet, row, column, SpreadsheetImportFileHelper.MaxCellPreviewLength));
            }

            if (values.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            response.TotalRows++;
            if (response.SampleRows.Count < SpreadsheetImportFileHelper.MaxSampleRows)
            {
                response.SampleRows.Add(values);
            }
        }

        return response;
    }

    /// <summary>Сухой прогон: сколько пропустят/упадут/создадут — без записи в БД.</summary>
    public async Task<SupervisorSummaryImportAnalyzeResponse> AnalyzeAsync(
        SupervisorSummaryImportCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        var data = SpreadsheetImportFileHelper.DecodeBase64(request.FileBase64);
        SpreadsheetImportFileHelper.ValidateFile(data, fileName: null);

        var response = new SupervisorSummaryImportAnalyzeResponse();
        using var workbook = SpreadsheetImportFileHelper.OpenWorkbook(data);
        var sheet = workbook.Worksheets.First();
        var (lastRow, lastColumn) = SpreadsheetImportFileHelper.GetUsedBounds(sheet);
        var headerRow = DetectHeaderRow(sheet, lastRow, lastColumn);
        var dataStart = headerRow + 1;
        var cols = ResolveMappedColumns(request, lastColumn);

        var brigadeIndex = await stoppageImport.LoadBrigadeIndexAsync(cancellationToken);
        var existingKeys = await LoadExistingKeysAsync(cancellationToken);
        var visitKeys = new HashSet<string>(StringComparer.Ordinal);
        var missingSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var row = dataStart; row <= lastRow; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (IsRowBlank(sheet, row, cols.WellCol, cols.BrigadeCol, cols.DateCol, cols.ViolationCol,
                    cols.ContractorCol, cols.OilCol, cols.WorkshopCol, cols.EnterpriseCol, cols.RepairCol,
                    cols.WorkTypeCol, cols.WorkDuringCol, cols.StartedCol, cols.EndedCol, cols.SupervisorCol,
                    cols.DescriptionCol, cols.MeasuresCol, cols.StopHoursCol, cols.PenaltyCol, cols.FixCol,
                    cols.NoteCol))
            {
                continue;
            }

            response.TotalRows++;

            var contractorRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, cols.ContractorCol);
            if (!IsMasterneftContractor(contractorRaw))
            {
                response.SkipNotMasterneft++;
                continue;
            }

            if (!SpreadsheetImportFileHelper.TryReadDateOnlyCell(sheet.Cell(row, cols.DateCol), out var visitDate)
                || visitDate is null)
            {
                AddAnalyzeError(response, row,
                    sheet.Cell(row, cols.DateCol).IsEmpty() ? RowErrorDateRequired : RowErrorDateInvalid);
                continue;
            }

            var brigadeRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, cols.BrigadeCol);
            if (string.IsNullOrWhiteSpace(brigadeRaw))
            {
                AddAnalyzeError(response, row, RowErrorBrigadeRequired);
                continue;
            }

            if (!TryResolveBrigadeByDigits(brigadeIndex, brigadeRaw, out var brigade))
            {
                var hint = ExtractBrigadeDigits(brigadeRaw);
                var detail = string.IsNullOrEmpty(hint) ? brigadeRaw.Trim() : $"{brigadeRaw.Trim()} → №{hint}";
                AddAnalyzeError(response, row, RowErrorBrigadeUnknown, detail);
                if (missingSeen.Add(detail) && response.MissingBrigades.Count < 100)
                {
                    response.MissingBrigades.Add(detail);
                }

                continue;
            }

            var well = SpreadsheetImportFileHelper.ReadCell(sheet, row, cols.WellCol).Trim();
            if (string.IsNullOrWhiteSpace(well))
            {
                AddAnalyzeError(response, row, RowErrorWellRequired);
                continue;
            }

            TimeOnly? startedAt = null;
            if (cols.StartedCol is int sCol
                && !SpreadsheetImportFileHelper.TryReadTimeOnlyCell(sheet.Cell(row, sCol), out startedAt))
            {
                AddAnalyzeError(response, row, RowErrorStartedAtInvalid);
                continue;
            }

            TimeOnly? endedAt = null;
            if (cols.EndedCol is int eCol
                && !SpreadsheetImportFileHelper.TryReadTimeOnlyCell(sheet.Cell(row, eCol), out endedAt))
            {
                AddAnalyzeError(response, row, RowErrorEndedAtInvalid);
                continue;
            }

            if (cols.StopHoursCol is int shCol)
            {
                var raw = SpreadsheetImportFileHelper.ReadCell(sheet, row, shCol);
                if (!string.IsNullOrWhiteSpace(raw)
                    && !SpreadsheetImportFileHelper.TryParseDecimal(raw, out _))
                {
                    AddAnalyzeError(response, row, RowErrorHoursInvalid);
                    continue;
                }
            }

            if (cols.PenaltyCol is int pCol)
            {
                var raw = SpreadsheetImportFileHelper.ReadCell(sheet, row, pCol);
                if (!string.IsNullOrWhiteSpace(raw)
                    && !SpreadsheetImportFileHelper.TryParseDecimal(raw, out _))
                {
                    AddAnalyzeError(response, row, RowErrorHoursInvalid);
                    continue;
                }
            }

            var supervisor = cols.SupervisorCol is int svCol
                ? SpreadsheetImportFileHelper.ReadCell(sheet, row, svCol).Trim()
                : string.Empty;

            var visitKey = BuildVisitKey(
                brigade.Id, well, visitDate.Value, startedAt, endedAt, supervisor);

            if (existingKeys.Contains(visitKey))
            {
                AddAnalyzeError(response, row, RowErrorDuplicate);
                response.DuplicateVisits++;
                continue;
            }

            response.OkRows++;
            visitKeys.Add(visitKey);
        }

        response.EstimatedVisits = visitKeys.Count;
        return response;
    }

    public async Task<SpreadsheetImportCommitResponse> CommitAsync(
        SupervisorSummaryImportCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        var data = SpreadsheetImportFileHelper.DecodeBase64(request.FileBase64);
        SpreadsheetImportFileHelper.ValidateFile(data, fileName: null);

        var response = new SpreadsheetImportCommitResponse();

        using var workbook = SpreadsheetImportFileHelper.OpenWorkbook(data);
        var sheet = workbook.Worksheets.First();
        var (lastRow, lastColumn) = SpreadsheetImportFileHelper.GetUsedBounds(sheet);
        var headerRow = DetectHeaderRow(sheet, lastRow, lastColumn);
        var dataStart = headerRow + 1;

        var cols = ResolveMappedColumns(request, lastColumn);
        var wellCol = cols.WellCol;
        var brigadeCol = cols.BrigadeCol;
        var dateCol = cols.DateCol;
        var violationCol = cols.ViolationCol;
        var contractorCol = cols.ContractorCol;
        var oilCol = cols.OilCol;
        var workshopCol = cols.WorkshopCol;
        var enterpriseCol = cols.EnterpriseCol;
        var repairCol = cols.RepairCol;
        var workTypeCol = cols.WorkTypeCol;
        var workDuringCol = cols.WorkDuringCol;
        var startedCol = cols.StartedCol;
        var endedCol = cols.EndedCol;
        var supervisorCol = cols.SupervisorCol;
        var descriptionCol = cols.DescriptionCol;
        var measuresCol = cols.MeasuresCol;
        var stopHoursCol = cols.StopHoursCol;
        var penaltyCol = cols.PenaltyCol;
        var fixCol = cols.FixCol;
        var noteCol = cols.NoteCol;

        var brigadeIndex = await stoppageImport.LoadBrigadeIndexAsync(cancellationToken);
        var actIndex = await CatalogTextLookup.LoadActIndexAsync(db, cancellationToken);
        var existingKeys = await LoadExistingKeysAsync(cancellationToken);
        var seenInFile = new HashSet<string>(StringComparer.Ordinal);

        // Группы визитов: ключ → черновик (первый проход собирает, потом flush).
        var groups = new Dictionary<string, VisitDraft>(StringComparer.Ordinal);
        var groupOrder = new List<string>();
        var now = DateTimeOffset.UtcNow;

        for (var row = dataStart; row <= lastRow; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (IsRowBlank(sheet, row, wellCol, brigadeCol, dateCol, violationCol, contractorCol,
                    oilCol, workshopCol, enterpriseCol, repairCol,
                    workTypeCol, workDuringCol, startedCol, endedCol, supervisorCol,
                    descriptionCol, measuresCol, stopHoursCol, penaltyCol, fixCol, noteCol))
            {
                continue;
            }

            // Не мастернефть — строку пропускаем (в сводку не пишем).
            var contractorRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, contractorCol);
            if (!IsMasterneftContractor(contractorRaw))
            {
                response.Skipped++;
                continue;
            }

            if (!SpreadsheetImportFileHelper.TryReadDateOnlyCell(sheet.Cell(row, dateCol), out var visitDate)
                || visitDate is null)
            {
                AddError(response, row, sheet.Cell(row, dateCol).IsEmpty()
                    ? RowErrorDateRequired
                    : RowErrorDateInvalid);
                continue;
            }

            var brigadeRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, brigadeCol);
            if (string.IsNullOrWhiteSpace(brigadeRaw))
            {
                AddError(response, row, RowErrorBrigadeRequired);
                continue;
            }

            // Сначала полный матч (КРС-219 / №205), иначе первая группа цифр — без склейки «205/1»→«2051».
            if (!TryResolveBrigadeByDigits(brigadeIndex, brigadeRaw, out var brigade))
            {
                var hint = ExtractBrigadeDigits(brigadeRaw);
                AddError(
                    response,
                    row,
                    RowErrorBrigadeUnknown,
                    string.IsNullOrEmpty(hint) ? brigadeRaw.Trim() : $"{brigadeRaw.Trim()} → №{hint}");
                continue;
            }

            var well = SpreadsheetImportFileHelper.ReadCell(sheet, row, wellCol).Trim();
            if (string.IsNullOrWhiteSpace(well))
            {
                AddError(response, row, RowErrorWellRequired);
                continue;
            }

            TimeOnly? startedAt = null;
            if (startedCol is int sCol)
            {
                if (!SpreadsheetImportFileHelper.TryReadTimeOnlyCell(sheet.Cell(row, sCol), out startedAt))
                {
                    AddError(response, row, RowErrorStartedAtInvalid);
                    continue;
                }
            }

            TimeOnly? endedAt = null;
            if (endedCol is int eCol)
            {
                if (!SpreadsheetImportFileHelper.TryReadTimeOnlyCell(sheet.Cell(row, eCol), out endedAt))
                {
                    AddError(response, row, RowErrorEndedAtInvalid);
                    continue;
                }
            }

            var supervisor = supervisorCol is int svCol
                ? SpreadsheetImportFileHelper.ReadCell(sheet, row, svCol).Trim()
                : string.Empty;

            decimal stopHours = 0;
            if (stopHoursCol is int shCol)
            {
                var raw = SpreadsheetImportFileHelper.ReadCell(sheet, row, shCol);
                if (!string.IsNullOrWhiteSpace(raw)
                    && !SpreadsheetImportFileHelper.TryParseDecimal(raw, out stopHours))
                {
                    AddError(response, row, RowErrorHoursInvalid);
                    continue;
                }
            }

            decimal penaltyHours = 0;
            if (penaltyCol is int pCol)
            {
                var raw = SpreadsheetImportFileHelper.ReadCell(sheet, row, pCol);
                if (!string.IsNullOrWhiteSpace(raw)
                    && !SpreadsheetImportFileHelper.TryParseDecimal(raw, out penaltyHours))
                {
                    AddError(response, row, RowErrorHoursInvalid);
                    continue;
                }
            }

            var visitKey = BuildVisitKey(
                brigade.Id, well, visitDate.Value, startedAt, endedAt, supervisor);

            if (existingKeys.Contains(visitKey))
            {
                AddError(response, row, RowErrorDuplicate);
                continue;
            }

            if (!groups.TryGetValue(visitKey, out var draft))
            {
                seenInFile.Add(visitKey);
                draft = new VisitDraft
                {
                    BrigadeUserId = brigade.Id,
                    BrigadeName = brigade.DisplayName,
                    BrigadeNumberSnapshot = brigade.BrigadeNumber?.Trim() ?? string.Empty,
                    WellNumber = Truncate(well, 100),
                    OilField = ReadOpt(sheet, row, oilCol, 200),
                    Workshop = ReadOpt(sheet, row, workshopCol, 200),
                    Enterprise = ReadOpt(sheet, row, enterpriseCol, 300),
                    RepairCode = ReadOpt(sheet, row, repairCol, 100),
                    WorkType = ReadOpt(sheet, row, workTypeCol, 500),
                    WorkDuringVisit = ReadOpt(sheet, row, workDuringCol, 2000),
                    VisitDate = visitDate.Value,
                    StartedAt = startedAt,
                    EndedAt = endedAt,
                    SupervisorName = Truncate(supervisor, 200)
                };
                groups[visitKey] = draft;
                groupOrder.Add(visitKey);
            }
            else
            {
                // Дополняем пустые поля визита из последующих строк группы.
                draft.OilField ??= ReadOpt(sheet, row, oilCol, 200);
                draft.Workshop ??= ReadOpt(sheet, row, workshopCol, 200);
                draft.Enterprise ??= ReadOpt(sheet, row, enterpriseCol, 300);
                draft.RepairCode ??= ReadOpt(sheet, row, repairCol, 100);
                draft.WorkType ??= ReadOpt(sheet, row, workTypeCol, 500);
                draft.WorkDuringVisit ??= ReadOpt(sheet, row, workDuringCol, 2000);
            }

            var violationType = violationCol is int violCol
                ? SpreadsheetImportFileHelper.ReadCell(sheet, row, violCol).Trim()
                : string.Empty;
            var description = descriptionCol is int dCol
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, dCol))
                : null;
            var measures = measuresCol is int mCol
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, mCol))
                : null;
            var fix = fixCol is int fCol
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, fCol))
                : null;
            var note = noteCol is int nCol
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, nCol))
                : null;

            // Пустая ячейка / несмапленный столбец — визит без нарушений, dummy-строку не создаём.
            if (string.IsNullOrWhiteSpace(violationType)
                && description is null
                && measures is null
                && stopHours == 0
                && penaltyHours == 0
                && fix is null
                && note is null)
            {
                continue;
            }

            Guid? actItemId = null;
            var isManual = true;
            var typeText = Truncate(violationType, 2000);
            if (!string.IsNullOrWhiteSpace(violationType))
            {
                var (id, text, manual) = await ResolveActAsync(actIndex, violationType, cancellationToken);
                actItemId = id;
                typeText = Truncate(text, 2000);
                isManual = manual;
            }

            draft.Violations.Add(new ViolationDraft
            {
                ActItemId = actItemId,
                ViolationTypeText = typeText,
                IsManual = isManual,
                Description = TruncateNullable(description, 4000),
                MeasuresTaken = TruncateNullable(measures, 500),
                StopHours = stopHours,
                PenaltyHours = penaltyHours,
                FixProposal = TruncateNullable(fix, 2000),
                Note = TruncateNullable(note, 2000)
            });
        }

        var dirty = 0;
        foreach (var key in groupOrder)
        {
            var draft = groups[key];
            if (existingKeys.Contains(key))
            {
                response.Skipped++;
                continue;
            }

            var visit = new SupervisorVisit
            {
                Id = Guid.NewGuid(),
                BrigadeUserId = draft.BrigadeUserId,
                BrigadeName = draft.BrigadeName,
                BrigadeNumberSnapshot = draft.BrigadeNumberSnapshot,
                WellNumber = draft.WellNumber,
                OilField = draft.OilField,
                Workshop = draft.Workshop,
                Enterprise = draft.Enterprise,
                Contractor = null,
                RepairCode = draft.RepairCode,
                WorkType = draft.WorkType,
                WorkDuringVisit = draft.WorkDuringVisit,
                VisitDate = draft.VisitDate,
                StartedAt = draft.StartedAt,
                EndedAt = draft.EndedAt,
                SupervisorName = draft.SupervisorName,
                CreatedAt = now
            };

            var order = 0;
            foreach (var v in draft.Violations)
            {
                visit.Violations.Add(new SupervisorViolation
                {
                    Id = Guid.NewGuid(),
                    VisitId = visit.Id,
                    ActItemId = v.ActItemId,
                    ViolationTypeText = string.IsNullOrWhiteSpace(v.ViolationTypeText)
                        ? "—"
                        : v.ViolationTypeText,
                    IsManual = v.IsManual,
                    Description = v.Description,
                    MeasuresTaken = v.MeasuresTaken,
                    StopHours = v.StopHours,
                    PenaltyHours = v.PenaltyHours,
                    FixProposal = v.FixProposal,
                    Note = v.Note,
                    SortOrder = order++
                });
            }

            db.SupervisorVisits.Add(visit);
            existingKeys.Add(key);
            response.Created++;
            dirty++;

            if (dirty >= 50)
            {
                await db.SaveChangesAsync(cancellationToken);
                dirty = 0;
            }
        }

        if (dirty > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return response;
    }

    /// <summary>
    /// Файл «Сводка супервайзера» часто имеет 2–3 строки шапки.
    /// Не путать строку-группу («Скважина» + «Работа бригады…») с реальной шапкой
    /// («№ скважины» + «Бригада»).
    /// </summary>
    internal static int DetectHeaderRow(IXLWorksheet sheet, int lastRow, int lastColumn)
    {
        var scanTo = Math.Min(lastRow, 15);
        var fallback = 0;

        for (var row = 1; row <= scanTo; row++)
        {
            var hasWellExact = false;
            var hasWellLoose = false;
            var hasBrigadeExact = false;
            var hasBrigadeLoose = false;

            for (var col = 1; col <= lastColumn; col++)
            {
                var h = SpreadsheetImportFileHelper.NormalizeHeader(
                    SpreadsheetImportFileHelper.ReadCell(sheet, row, col));
                if (h.Length == 0)
                {
                    continue;
                }

                // «№скважины» / «номерскважины» — точный признак строки заголовков.
                if (h is "№скважины" or "номерскважины" or "скважина"
                    || h.StartsWith("№скважин", StringComparison.Ordinal)
                    || h.StartsWith("номерскважин", StringComparison.Ordinal))
                {
                    hasWellExact = true;
                }
                else if (h.Contains("скважин", StringComparison.Ordinal))
                {
                    hasWellLoose = true;
                }

                // Только колонка «Бригада», не «Работа бригады на время проверки».
                if (h is "бригада" or "№бригады" or "номербригады"
                    || h.StartsWith("бригада(", StringComparison.Ordinal))
                {
                    hasBrigadeExact = true;
                }
                else if (h == "бригад" || (h.StartsWith("бригад", StringComparison.Ordinal)
                                           && !h.Contains("работ", StringComparison.Ordinal)))
                {
                    hasBrigadeLoose = true;
                }
            }

            if (hasWellExact && hasBrigadeExact)
            {
                return row;
            }

            if (fallback == 0 && (hasWellExact || hasWellLoose) && (hasBrigadeExact || hasBrigadeLoose))
            {
                fallback = row;
            }
        }

        return fallback > 0 ? fallback : 1;
    }

    private async Task<(Guid? Id, string Text, bool IsManual)> ResolveActAsync(
        CatalogTextLookup.ActCatalogIndex index,
        string raw,
        CancellationToken cancellationToken)
    {
        var trimmed = raw.Trim();
        var key = CatalogTextLookup.NormKey(trimmed);
        if (string.IsNullOrEmpty(key))
        {
            return (null, trimmed, true);
        }

        if (index.ByKey.TryGetValue(key, out var lite))
        {
            if (!lite.IsActive)
            {
                await CatalogTextLookup.EnsureActActiveAsync(db, lite, cancellationToken);
                lite.IsActive = true;
            }

            return (lite.Id, lite.Text, false);
        }

        var entity = new StoppageActItem
        {
            Id = Guid.NewGuid(),
            Text = Truncate(trimmed, 2000),
            IsActive = true,
            SortOrder = ++index.MaxSortOrder,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.StoppageActItems.Add(entity);
        await db.SaveChangesAsync(cancellationToken);

        lite = new CatalogTextLookup.ActCatalogLite
        {
            Id = entity.Id,
            Text = entity.Text,
            IsActive = true,
            SortOrder = entity.SortOrder
        };
        index.ById[lite.Id] = lite;
        index.ByKey[key] = lite;
        return (lite.Id, lite.Text, false);
    }

    private async Task<HashSet<string>> LoadExistingKeysAsync(CancellationToken cancellationToken)
    {
        var rows = await db.SupervisorVisits.AsNoTracking()
            .Select(x => new
            {
                x.BrigadeUserId,
                x.WellNumber,
                x.VisitDate,
                x.StartedAt,
                x.EndedAt,
                x.SupervisorName
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => BuildVisitKey(
                x.BrigadeUserId, x.WellNumber, x.VisitDate, x.StartedAt, x.EndedAt, x.SupervisorName))
            .ToHashSet(StringComparer.Ordinal);
    }

    internal static string BuildVisitKey(
        Guid brigadeUserId,
        string well,
        DateOnly visitDate,
        TimeOnly? startedAt,
        TimeOnly? endedAt,
        string? supervisor)
    {
        return string.Join('|',
            brigadeUserId.ToString("N"),
            CatalogTextLookup.NormKey(well),
            visitDate.ToString("yyyy-MM-dd"),
            startedAt?.ToString("HH:mm") ?? string.Empty,
            endedAt?.ToString("HH:mm") ?? string.Empty,
            CatalogTextLookup.NormKey(supervisor));
    }

    /// <summary>Только строки подрядчика с «мастернефть» (без учёта регистра/ё).</summary>
    internal static bool IsMasterneftContractor(string? raw)
    {
        var key = CatalogTextLookup.NormKey(raw);
        return key.Contains("мастернефть", StringComparison.Ordinal);
    }

    /// <summary>
    /// Бригада: полный разбор как у остановок, иначе первая группа цифр («№205», «бр. 7»).
    /// Не склеиваем все цифры ячейки — «205/1» не должно стать «2051».
    /// </summary>
    internal static bool TryResolveBrigadeByDigits(
        BrigadeStoppageImportService.BrigadeLookupIndex index,
        string raw,
        out BrigadeStoppageImportService.BrigadeLite brigade)
    {
        if (BrigadeStoppageImportService.TryResolveBrigade(index, raw, out brigade))
        {
            return true;
        }

        var digits = ExtractBrigadeDigits(raw);
        if (string.IsNullOrEmpty(digits))
        {
            brigade = null!;
            return false;
        }

        return BrigadeStoppageImportService.TryResolveBrigade(index, digits, out brigade);
    }

    /// <summary>Первая группа 1–6 цифр, без ведущих нулей.</summary>
    internal static string ExtractBrigadeDigits(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var m = Regex.Match(raw, @"\d{1,6}");
        if (!m.Success)
        {
            return string.Empty;
        }

        var digits = m.Value.TrimStart('0');
        return digits.Length == 0 ? "0" : digits;
    }

    private static string? ReadOpt(IXLWorksheet sheet, int row, int? col, int maxLen)
    {
        if (col is not int c)
        {
            return null;
        }

        return TruncateNullable(NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, c)), maxLen);
    }

    private static bool IsRowBlank(IXLWorksheet sheet, int row, params int?[] cols) =>
        cols.Where(c => c is int).Cast<int>()
            .All(c => string.IsNullOrWhiteSpace(SpreadsheetImportFileHelper.ReadCell(sheet, row, c)));

    private static void AddError(
        SpreadsheetImportCommitResponse response,
        int row,
        string code,
        string? detail = null)
    {
        response.Errors++;
        if (response.ErrorRows.Count < SpreadsheetImportFileHelper.MaxErrorRowsReturned)
        {
            response.ErrorRows.Add(new SpreadsheetImportRowError
            {
                RowNumber = row,
                Code = code,
                Detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim()
            });
        }
    }

    private static void AddAnalyzeError(
        SupervisorSummaryImportAnalyzeResponse response,
        int row,
        string code,
        string? detail = null)
    {
        response.ErrorRows++;
        if (response.SampleErrors.Count < SpreadsheetImportFileHelper.MaxErrorRowsReturned)
        {
            response.SampleErrors.Add(new SpreadsheetImportRowError
            {
                RowNumber = row,
                Code = code,
                Detail = string.IsNullOrWhiteSpace(detail) ? null : detail.Trim()
            });
        }
    }

    private static MappedColumns ResolveMappedColumns(
        SupervisorSummaryImportCommitRequest request,
        int lastColumn)
    {
        var wellCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.WellNumberColumn, lastColumn);
        var brigadeCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.BrigadeColumn, lastColumn);
        var dateCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.VisitDateColumn, lastColumn);
        var contractorCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.ContractorColumn, lastColumn);
        // Нарушения необязательны: столбец можно не мапить, пустая ячейка = визит без пунктов.
        var violationCol = SpreadsheetImportFileHelper.ToExcelColumn(request.ViolationTypeColumn, lastColumn);

        var required = new[] { wellCol, brigadeCol, dateCol, contractorCol };
        if (required.Distinct().Count() != required.Length)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        // Опциональный столбец нарушений не должен совпадать с обязательными.
        if (violationCol is int vc && required.Contains(vc))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        return new MappedColumns(
            wellCol,
            brigadeCol,
            dateCol,
            violationCol,
            contractorCol,
            SpreadsheetImportFileHelper.ToExcelColumn(request.OilFieldColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.WorkshopColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.EnterpriseColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.RepairCodeColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.WorkTypeColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.WorkDuringVisitColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.StartedAtColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.EndedAtColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.SupervisorColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.DescriptionColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.MeasuresTakenColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.StopHoursColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.PenaltyHoursColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.FixProposalColumn, lastColumn),
            SpreadsheetImportFileHelper.ToExcelColumn(request.NoteColumn, lastColumn));
    }

    private readonly record struct MappedColumns(
        int WellCol,
        int BrigadeCol,
        int DateCol,
        int? ViolationCol,
        int ContractorCol,
        int? OilCol,
        int? WorkshopCol,
        int? EnterpriseCol,
        int? RepairCol,
        int? WorkTypeCol,
        int? WorkDuringCol,
        int? StartedCol,
        int? EndedCol,
        int? SupervisorCol,
        int? DescriptionCol,
        int? MeasuresCol,
        int? StopHoursCol,
        int? PenaltyCol,
        int? FixCol,
        int? NoteCol);

    private static string? NullIfEmpty(string? s) =>
        string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max];

    private static string? TruncateNullable(string? s, int max) =>
        s is null ? null : Truncate(s, max);

    private sealed class VisitDraft
    {
        public Guid BrigadeUserId { get; init; }
        public string BrigadeName { get; init; } = string.Empty;
        public string BrigadeNumberSnapshot { get; init; } = string.Empty;
        public string WellNumber { get; init; } = string.Empty;
        public string? OilField { get; set; }
        public string? Workshop { get; set; }
        public string? Enterprise { get; set; }
        public string? RepairCode { get; set; }
        public string? WorkType { get; set; }
        public string? WorkDuringVisit { get; set; }
        public DateOnly VisitDate { get; init; }
        public TimeOnly? StartedAt { get; init; }
        public TimeOnly? EndedAt { get; init; }
        public string SupervisorName { get; init; } = string.Empty;
        public List<ViolationDraft> Violations { get; } = [];
    }

    private sealed class ViolationDraft
    {
        public Guid? ActItemId { get; init; }
        public string ViolationTypeText { get; init; } = string.Empty;
        public bool IsManual { get; init; }
        public string? Description { get; init; }
        public string? MeasuresTaken { get; init; }
        public decimal StopHours { get; init; }
        public decimal PenaltyHours { get; init; }
        public string? FixProposal { get; init; }
        public string? Note { get; init; }
    }
}
