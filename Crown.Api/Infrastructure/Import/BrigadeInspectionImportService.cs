using ClosedXML.Excel;
using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Domain.Entities;
using Crown.Infrastructure.Persistence;
using Crown.Infrastructure.Time;
using Microsoft.EntityFrameworkCore;

namespace Crown.Infrastructure.Import;

/// <summary>
/// Импорт проверок/ППК из xlsx (колонки как у экспорта Супервайзинга).
/// Матчинг бригад — тот же, что у остановок; пункты акта не создаём в справочнике.
/// Нарушения необязательны: строка без пунктов создаёт проверку с нулевым числом замечаний.
/// </summary>
public sealed class BrigadeInspectionImportService(
    AppDbContext db,
    BrigadeStoppageImportService stoppageImport,
    AppTimeZone time)
{
    private const string RowErrorDateRequired = "date_required";
    private const string RowErrorDateInvalid = "date_invalid";
    private const string RowErrorBrigadeRequired = "brigade_required";
    private const string RowErrorBrigadeUnknown = "brigade_unknown";
    private const string RowErrorCheckerRequired = "checker_required";
    private const string RowErrorOutcomeRequired = "outcome_required";
    private const string RowErrorOutcomeInvalid = "outcome_invalid";
    private const string RowErrorDuplicate = "duplicate";
    private const int CommitEvery = 40;

    public SpreadsheetImportPreviewResponse Preview(byte[] data, string? fileName) =>
        SpreadsheetImportFileHelper.Preview(data, fileName);

    public async Task<SpreadsheetImportCommitResponse> CommitAsync(
        SpreadsheetImportCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseKind(request.InspectionKind, out var kind))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        var today = time.GetToday();
        var supervisingProfile = kind is BrigadeInspectionKind.Supervising or BrigadeInspectionKind.Ppk;

        var data = SpreadsheetImportFileHelper.DecodeBase64(request.FileBase64);
        SpreadsheetImportFileHelper.ValidateFile(data, fileName: null);

        var response = new SpreadsheetImportCommitResponse();
        using var workbook = SpreadsheetImportFileHelper.OpenWorkbook(data);
        var sheet = workbook.Worksheets.First();
        var (lastRow, lastColumn) = SpreadsheetImportFileHelper.GetUsedBounds(sheet);

        var dateCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.ReportDateColumn, lastColumn);
        var brigadeCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.BrigadeColumn, lastColumn);
        var masterCol = SpreadsheetImportFileHelper.ToExcelColumn(request.MasterColumn, lastColumn);
        // П/З/О обязателен только для Супервайзинга / ППК.
        var outcomeCol = supervisingProfile
            ? SpreadsheetImportFileHelper.RequireExcelColumn(request.OutcomeColumn, lastColumn)
            : SpreadsheetImportFileHelper.ToExcelColumn(request.OutcomeColumn, lastColumn);
        // Нарушения необязательны: столбец можно не мапить, пустая ячейка = проверка без пунктов.
        var remarksCol = SpreadsheetImportFileHelper.ToExcelColumn(request.RemarksColumn, lastColumn);
        var checkerCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.CheckerColumn, lastColumn);
        var wellCol = SpreadsheetImportFileHelper.ToExcelColumn(request.WellColumn, lastColumn);
        var checkerPosCol = SpreadsheetImportFileHelper.ToExcelColumn(request.CheckerPositionColumn, lastColumn);
        var stopPointCol = SpreadsheetImportFileHelper.ToExcelColumn(request.StopPointColumn, lastColumn);
        var hasExplCol = SpreadsheetImportFileHelper.ToExcelColumn(request.HasExplanationColumn, lastColumn);
        var fixDateCol = SpreadsheetImportFileHelper.ToExcelColumn(request.FixDateColumn, lastColumn);
        var fixReportCol = SpreadsheetImportFileHelper.ToExcelColumn(request.FixReportColumn, lastColumn);
        var fixResponsibleCol = SpreadsheetImportFileHelper.ToExcelColumn(request.FixResponsibleColumn, lastColumn);
        var prescriptionCol = SpreadsheetImportFileHelper.ToExcelColumn(request.PrescriptionNumberColumn, lastColumn);
        var reportSentCol = SpreadsheetImportFileHelper.ToExcelColumn(request.ReportSentColumn, lastColumn);

        int[] required = supervisingProfile
            ? [dateCol, brigadeCol, outcomeCol!.Value, checkerCol]
            : [dateCol, brigadeCol, checkerCol];
        if (required.Distinct().Count() != required.Length)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        // Опциональные мастер и нарушения не должны совпадать с обязательными столбцами.
        if (masterCol is int mc && required.Contains(mc))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        if (remarksCol is int rc && required.Contains(rc))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        var brigadeIndex = await stoppageImport.LoadBrigadeIndexAsync(cancellationToken);
        var actIndex = await CatalogTextLookup.LoadActIndexAsync(db, cancellationToken);
        var existingKeys = await LoadExistingKeysAsync(kind, cancellationToken);
        var seenInFile = new HashSet<string>(StringComparer.Ordinal);
        // ОКН: строки одного предписания (дата + бригада + № + проверяющий) — одна проверка с несколькими нарушениями.
        var oknGroups = new Dictionary<string, BrigadeInspection>(StringComparer.Ordinal);

        var nextSeq = await db.BrigadeInspections.AsNoTracking()
            .Where(x => x.Kind == kind)
            .MaxAsync(x => (int?)x.SequenceNo, cancellationToken) ?? 0;

        var dirty = 0;
        var now = DateTimeOffset.UtcNow;

        for (var row = 2; row <= lastRow; row++)
        {
            var blankCols = supervisingProfile
                ? new[] { dateCol, brigadeCol, outcomeCol!.Value, checkerCol }
                : new[] { dateCol, brigadeCol, checkerCol };
            if (IsRowBlank(sheet, row, AppendOptionalCol(blankCols, remarksCol)))
            {
                continue;
            }

            DateOnly? reportDate = null;
            if (!SpreadsheetImportFileHelper.TryReadDateOnlyCell(sheet.Cell(row, dateCol), out reportDate)
                || reportDate is null)
            {
                var dateRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, dateCol);
                if (string.IsNullOrWhiteSpace(dateRaw))
                {
                    AddError(response, row, RowErrorDateRequired);
                    continue;
                }

                if (!SpreadsheetImportFileHelper.TryParseDateOnly(dateRaw, out reportDate) || reportDate is null)
                {
                    AddError(response, row, RowErrorDateInvalid);
                    continue;
                }
            }

            var brigadeRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, brigadeCol);
            if (string.IsNullOrWhiteSpace(brigadeRaw))
            {
                AddError(response, row, RowErrorBrigadeRequired);
                continue;
            }

            if (!BrigadeStoppageImportService.TryResolveBrigade(brigadeIndex, brigadeRaw, out var brigade))
            {
                AddError(response, row, RowErrorBrigadeUnknown);
                continue;
            }

            var masterName = masterCol is int mCol
                ? SpreadsheetImportFileHelper.ReadCell(sheet, row, mCol).Trim()
                : string.Empty;

            var checkerName = SpreadsheetImportFileHelper.ReadCell(sheet, row, checkerCol).Trim();
            if (checkerName.Length == 0)
            {
                AddError(response, row, RowErrorCheckerRequired);
                continue;
            }

            BrigadeInspectionOutcome? outcome = null;
            if (supervisingProfile)
            {
                var outcomeRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, outcomeCol!.Value);
                if (string.IsNullOrWhiteSpace(outcomeRaw))
                {
                    AddError(response, row, RowErrorOutcomeRequired);
                    continue;
                }

                if (!TryParseOutcome(outcomeRaw, out var parsedOutcome))
                {
                    AddError(response, row, RowErrorOutcomeInvalid);
                    continue;
                }

                outcome = parsedOutcome;
            }

            var remarkRaw = remarksCol is int remCol ? ReadRemarkCell(sheet, row, remCol) : string.Empty;
            var remarkLines = BrigadeStoppageImportService.ParseRemarkLines(remarkRaw);

            var prescriptionNumber = kind == BrigadeInspectionKind.Okn && prescriptionCol is int pCol
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, pCol))
                : null;
            var dedupeKey = kind == BrigadeInspectionKind.Okn
                ? BuildOknGroupKey(brigade.Id, reportDate.Value, prescriptionNumber, checkerName, masterName, row)
                : BuildDedupeKey(
                    kind,
                    brigade.Id,
                    reportDate.Value,
                    masterName,
                    checkerName,
                    outcome);
            if (kind == BrigadeInspectionKind.Okn && oknGroups.TryGetValue(dedupeKey, out var grouped))
            {
                // Повторная строка того же предписания дописывает нарушения, отдельную проверку не создаёт.
                AppendRemarks(grouped, remarkLines, actIndex, today);
                continue;
            }

            if (!seenInFile.Add(dedupeKey) || existingKeys.Contains(dedupeKey))
            {
                AddError(response, row, RowErrorDuplicate);
                response.Skipped++;
                continue;
            }

            existingKeys.Add(dedupeKey);
            nextSeq++;

            var well = wellCol is int wc
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, wc))
                : null;
            var checkerPos = checkerPosCol is int cpc
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, cpc))
                : null;
            var stopPoint = supervisingProfile
                && stopPointCol is int spc
                && ParseYesNo(SpreadsheetImportFileHelper.ReadCell(sheet, row, spc));
            var hasExplanation = supervisingProfile
                && hasExplCol is int hec
                && ParseYesNo(SpreadsheetImportFileHelper.ReadCell(sheet, row, hec));

            DateOnly? fixDate = null;
            string? fixDateManual = null;
            var fixDateIsManual = false;
            if (fixDateCol is int fdc)
            {
                if (SpreadsheetImportFileHelper.TryReadDateOnlyCell(sheet.Cell(row, fdc), out var fd) && fd is not null)
                {
                    fixDate = fd;
                }
                else
                {
                    var fixRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, fdc).Trim();
                    if (fixRaw.Length > 0)
                    {
                        if (SpreadsheetImportFileHelper.TryParseDateOnly(fixRaw, out var parsed) && parsed is not null)
                        {
                            fixDate = parsed;
                        }
                        else
                        {
                            fixDateIsManual = true;
                            fixDateManual = fixRaw;
                        }
                    }
                }
            }

            var fixReport = kind == BrigadeInspectionKind.Pbiot && fixReportCol is int frc
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, frc))
                : null;
            string? fixResponsibleText = null;
            string? fixResponsibleName = null;
            if (fixResponsibleCol is int fresp
                && kind is BrigadeInspectionKind.Pdk or BrigadeInspectionKind.Pbiot)
            {
                var resp = NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, fresp));
                if (kind == BrigadeInspectionKind.Pdk)
                {
                    fixResponsibleText = resp;
                }
                else
                {
                    fixResponsibleName = resp;
                }
            }

            DateOnly? reportSentDate = null;
            if (kind == BrigadeInspectionKind.Okn && reportSentCol is int rsCol)
            {
                if (SpreadsheetImportFileHelper.TryReadDateOnlyCell(sheet.Cell(row, rsCol), out var sent) && sent is not null)
                {
                    reportSentDate = sent;
                }
                else
                {
                    var sentRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, rsCol).Trim();
                    if (sentRaw.Length > 0
                        && SpreadsheetImportFileHelper.TryParseDateOnly(sentRaw, out var parsedSent)
                        && parsedSent is not null)
                    {
                        reportSentDate = parsedSent;
                    }
                }
            }

            var entity = new BrigadeInspection
            {
                Id = Guid.NewGuid(),
                Kind = kind,
                SequenceNo = nextSeq,
                ReportDate = reportDate.Value,
                Workshop = (brigade.Workshop ?? string.Empty).Trim(),
                BrigadeUserId = brigade.Id,
                BrigadeNumberSnapshot = (brigade.BrigadeNumber ?? string.Empty).Trim(),
                MasterName = masterName,
                Well = kind == BrigadeInspectionKind.Okn ? null : well,
                CheckerName = checkerName,
                CheckerPosition = checkerPos,
                Outcome = outcome,
                StopPoint = stopPoint,
                HasExplanation = hasExplanation,
                FixDate = fixDate,
                FixDateIsManual = fixDateIsManual,
                FixDateManualText = fixDateManual,
                FixReportText = fixReport,
                FixResponsibleText = fixResponsibleText,
                FixResponsibleName = fixResponsibleName,
                PrescriptionNumber = prescriptionNumber,
                ReportSentDate = reportSentDate,
                CreatedAt = now
            };

            AppendRemarks(entity, remarkLines, actIndex, today);
            if (kind == BrigadeInspectionKind.Okn)
            {
                oknGroups[dedupeKey] = entity;
            }

            db.BrigadeInspections.Add(entity);
            response.Created++;
            dirty++;

            if (dirty >= CommitEvery)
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

    /// <summary>Сухой прогон: те же проверки, что у импорта, без записи.</summary>
    public async Task<SpreadsheetImportAnalyzeResponse> AnalyzeAsync(
        SpreadsheetImportCommitRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!TryParseKind(request.InspectionKind, out var kind))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        var supervisingProfile = kind is BrigadeInspectionKind.Supervising or BrigadeInspectionKind.Ppk;
        var data = SpreadsheetImportFileHelper.DecodeBase64(request.FileBase64);
        SpreadsheetImportFileHelper.ValidateFile(data, fileName: null);

        var response = new SpreadsheetImportAnalyzeResponse();
        using var workbook = SpreadsheetImportFileHelper.OpenWorkbook(data);
        var sheet = workbook.Worksheets.First();
        var (lastRow, lastColumn) = SpreadsheetImportFileHelper.GetUsedBounds(sheet);

        var dateCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.ReportDateColumn, lastColumn);
        var brigadeCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.BrigadeColumn, lastColumn);
        var masterCol = SpreadsheetImportFileHelper.ToExcelColumn(request.MasterColumn, lastColumn);
        var outcomeCol = supervisingProfile
            ? SpreadsheetImportFileHelper.RequireExcelColumn(request.OutcomeColumn, lastColumn)
            : SpreadsheetImportFileHelper.ToExcelColumn(request.OutcomeColumn, lastColumn);
        var remarksCol = SpreadsheetImportFileHelper.ToExcelColumn(request.RemarksColumn, lastColumn);
        var checkerCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.CheckerColumn, lastColumn);
        var prescriptionCol = SpreadsheetImportFileHelper.ToExcelColumn(request.PrescriptionNumberColumn, lastColumn);

        int[] required = supervisingProfile
            ? [dateCol, brigadeCol, outcomeCol!.Value, checkerCol]
            : [dateCol, brigadeCol, checkerCol];
        if (required.Distinct().Count() != required.Length)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        if (masterCol is int mc && required.Contains(mc))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        if (remarksCol is int rc && required.Contains(rc))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        var brigadeIndex = await stoppageImport.LoadBrigadeIndexAsync(cancellationToken);
        var existingKeys = await LoadExistingKeysAsync(kind, cancellationToken);
        var seenInFile = new HashSet<string>(StringComparer.Ordinal);
        var oknGroups = new HashSet<string>(StringComparer.Ordinal);
        var missingSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var row = 2; row <= lastRow; row++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var blankCols = supervisingProfile
                ? new[] { dateCol, brigadeCol, outcomeCol!.Value, checkerCol }
                : new[] { dateCol, brigadeCol, checkerCol };
            if (IsRowBlank(sheet, row, AppendOptionalCol(blankCols, remarksCol)))
            {
                continue;
            }

            response.TotalRows++;

            DateOnly? reportDate = null;
            if (!SpreadsheetImportFileHelper.TryReadDateOnlyCell(sheet.Cell(row, dateCol), out reportDate)
                || reportDate is null)
            {
                var dateRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, dateCol);
                if (string.IsNullOrWhiteSpace(dateRaw))
                {
                    AddAnalyzeError(response, row, RowErrorDateRequired);
                    continue;
                }

                if (!SpreadsheetImportFileHelper.TryParseDateOnly(dateRaw, out reportDate) || reportDate is null)
                {
                    AddAnalyzeError(response, row, RowErrorDateInvalid, dateRaw.Trim());
                    continue;
                }
            }

            var brigadeRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, brigadeCol);
            if (string.IsNullOrWhiteSpace(brigadeRaw))
            {
                AddAnalyzeError(response, row, RowErrorBrigadeRequired);
                continue;
            }

            if (!BrigadeStoppageImportService.TryResolveBrigade(brigadeIndex, brigadeRaw, out var brigade))
            {
                var detail = brigadeRaw.Trim();
                AddAnalyzeError(response, row, RowErrorBrigadeUnknown, detail);
                if (missingSeen.Add(detail) && response.MissingBrigades.Count < 100)
                {
                    response.MissingBrigades.Add(detail);
                }

                continue;
            }

            var masterName = masterCol is int mCol
                ? SpreadsheetImportFileHelper.ReadCell(sheet, row, mCol).Trim()
                : string.Empty;

            var checkerName = SpreadsheetImportFileHelper.ReadCell(sheet, row, checkerCol).Trim();
            if (checkerName.Length == 0)
            {
                AddAnalyzeError(response, row, RowErrorCheckerRequired);
                continue;
            }

            BrigadeInspectionOutcome? outcome = null;
            if (supervisingProfile)
            {
                var outcomeRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, outcomeCol!.Value);
                if (string.IsNullOrWhiteSpace(outcomeRaw))
                {
                    AddAnalyzeError(response, row, RowErrorOutcomeRequired);
                    continue;
                }

                if (!TryParseOutcome(outcomeRaw, out var parsedOutcome))
                {
                    AddAnalyzeError(response, row, RowErrorOutcomeInvalid, outcomeRaw.Trim());
                    continue;
                }

                outcome = parsedOutcome;
            }

            // Пустая ячейка / несмапленный столбец нарушений — проверка без пунктов акта.

            var prescriptionNumber = kind == BrigadeInspectionKind.Okn && prescriptionCol is int pCol
                ? NullIfEmpty(SpreadsheetImportFileHelper.ReadCell(sheet, row, pCol))
                : null;
            var dedupeKey = kind == BrigadeInspectionKind.Okn
                ? BuildOknGroupKey(brigade.Id, reportDate.Value, prescriptionNumber, checkerName, masterName, row)
                : BuildDedupeKey(kind, brigade.Id, reportDate.Value, masterName, checkerName, outcome);

            if (kind == BrigadeInspectionKind.Okn && oknGroups.Contains(dedupeKey))
            {
                response.MergedRows++;
                continue;
            }

            if (!seenInFile.Add(dedupeKey) || existingKeys.Contains(dedupeKey))
            {
                AddAnalyzeError(response, row, RowErrorDuplicate);
                response.Skipped++;
                response.Duplicates++;
                continue;
            }

            existingKeys.Add(dedupeKey);
            if (kind == BrigadeInspectionKind.Okn)
            {
                oknGroups.Add(dedupeKey);
            }

            response.OkRows++;
        }

        return response;
    }

    private static void AddAnalyzeError(
        SpreadsheetImportAnalyzeResponse response,
        int row,
        string code,
        string? detail = null)
    {
        response.Errors++;
        if (response.SampleErrors.Count < SpreadsheetImportFileHelper.MaxErrorRowsReturned)
        {
            response.SampleErrors.Add(new SpreadsheetImportRowError
            {
                RowNumber = row,
                Code = code,
                Detail = detail
            });
        }
    }

    private async Task<HashSet<string>> LoadExistingKeysAsync(
        BrigadeInspectionKind kind,
        CancellationToken cancellationToken)
    {
        if (kind == BrigadeInspectionKind.Okn)
        {
            var oknRows = await db.BrigadeInspections.AsNoTracking()
                .Where(x => x.Kind == kind)
                .Select(x => new
                {
                    x.BrigadeUserId,
                    x.ReportDate,
                    x.PrescriptionNumber,
                    x.CheckerName,
                    x.MasterName,
                    x.SequenceNo
                })
                .ToListAsync(cancellationToken);

            return oknRows
                .Select(x => BuildOknGroupKey(
                    x.BrigadeUserId,
                    x.ReportDate,
                    x.PrescriptionNumber,
                    x.CheckerName,
                    x.MasterName,
                    x.SequenceNo))
                .ToHashSet(StringComparer.Ordinal);
        }

        var rows = await db.BrigadeInspections.AsNoTracking()
            .Where(x => x.Kind == kind)
            .Select(x => new
            {
                x.BrigadeUserId,
                x.ReportDate,
                x.MasterName,
                x.CheckerName,
                x.Outcome
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => BuildDedupeKey(kind, x.BrigadeUserId, x.ReportDate, x.MasterName, x.CheckerName, x.Outcome))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Ключ группировки ОКН. Без № предписания строка не склеивается с другими.</summary>
    private static string BuildOknGroupKey(
        Guid brigadeUserId,
        DateOnly reportDate,
        string? prescriptionNumber,
        string checkerName,
        string masterName,
        int rowOrSeq)
    {
        var prescription = CatalogTextLookup.NormKey(prescriptionNumber);
        if (prescription.Length == 0)
        {
            return string.Join('|',
                "okn",
                brigadeUserId.ToString("N"),
                reportDate.ToString("yyyy-MM-dd"),
                CatalogTextLookup.NormKey(masterName),
                CatalogTextLookup.NormKey(checkerName),
                "row",
                rowOrSeq.ToString());
        }

        return string.Join('|',
            "okn",
            brigadeUserId.ToString("N"),
            reportDate.ToString("yyyy-MM-dd"),
            prescription,
            CatalogTextLookup.NormKey(checkerName));
    }

    private static void AppendRemarks(
        BrigadeInspection entity,
        List<(string Text, string Comment)> remarkLines,
        CatalogTextLookup.ActCatalogIndex actIndex,
        DateOnly today)
    {
        // Дата записи в прошлом или календарная дата устранения — «Устранено».
        // Ручной текст в дате устранения закрытием не считается.
        var resolved = entity.ReportDate < today
            || entity.FixDate is not null;
        var resolvedAt = resolved ? DateTimeOffset.UtcNow : (DateTimeOffset?)null;
        var sort = entity.Remarks.Count;
        foreach (var (text, comment) in remarkLines)
        {
            Guid? actId = null;
            var isManual = true;
            var snapshot = text.Trim();
            if (actIndex.ByKey.TryGetValue(CatalogTextLookup.NormKey(text), out var actLite))
            {
                actId = actLite.Id;
                snapshot = actLite.Text.Trim();
                isManual = false;
            }

            entity.Remarks.Add(new BrigadeInspectionRemark
            {
                Id = Guid.NewGuid(),
                InspectionId = entity.Id,
                ActItemId = actId,
                Text = snapshot,
                Comment = NullIfEmpty(comment),
                IsManual = isManual,
                IsResolved = resolved,
                ResolvedAt = resolvedAt,
                SortOrder = sort++
            });
        }
    }

    private static string BuildDedupeKey(
        BrigadeInspectionKind kind,
        Guid brigadeUserId,
        DateOnly reportDate,
        string masterName,
        string checkerName,
        BrigadeInspectionOutcome? outcome) =>
        string.Join('|',
            ((int)kind).ToString(),
            brigadeUserId.ToString("N"),
            reportDate.ToString("yyyy-MM-dd"),
            CatalogTextLookup.NormKey(masterName),
            CatalogTextLookup.NormKey(checkerName),
            outcome is null ? "" : ((int)outcome.Value).ToString());

    private static bool TryParseKind(string? raw, out BrigadeInspectionKind kind)
    {
        if (Enum.TryParse(raw?.Trim(), ignoreCase: true, out kind) && Enum.IsDefined(kind))
        {
            return true;
        }

        kind = default;
        return false;
    }

    private static bool TryParseOutcome(string raw, out BrigadeInspectionOutcome outcome)
    {
        var key = CatalogTextLookup.NormKey(raw);
        if (key is "предписание" or "п" or "prescription")
        {
            outcome = BrigadeInspectionOutcome.Prescription;
            return true;
        }

        if (key is "замечание" or "з" or "remark")
        {
            outcome = BrigadeInspectionOutcome.Remark;
            return true;
        }

        if (key is "остановка" or "о" or "stoppage")
        {
            outcome = BrigadeInspectionOutcome.Stoppage;
            return true;
        }

        // «П/З/О» и комбинированные ярлыки из экспорта.
        if (key.Contains("предписан", StringComparison.Ordinal))
        {
            outcome = BrigadeInspectionOutcome.Prescription;
            return true;
        }

        if (key.Contains("замечан", StringComparison.Ordinal))
        {
            outcome = BrigadeInspectionOutcome.Remark;
            return true;
        }

        if (key.Contains("останов", StringComparison.Ordinal))
        {
            outcome = BrigadeInspectionOutcome.Stoppage;
            return true;
        }

        outcome = default;
        return false;
    }

    private static bool ParseYesNo(string? raw)
    {
        var key = CatalogTextLookup.NormKey(raw);
        return key is "да" or "yes" or "y" or "1" or "true" or "+";
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string ReadRemarkCell(IXLWorksheet sheet, int row, int column)
    {
        var cell = sheet.Cell(row, column);
        if (cell.IsEmpty())
        {
            return string.Empty;
        }

        try
        {
            var s = cell.GetString();
            if (!string.IsNullOrWhiteSpace(s))
            {
                return s.Trim();
            }
        }
        catch
        {
            // fallback
        }

        return SpreadsheetImportFileHelper.ReadCell(sheet, row, column);
    }

    /// <summary>Пустая строка: обязательные поля и (если смаплен) столбец нарушений.</summary>
    private static int[] AppendOptionalCol(int[] cols, int? extra) =>
        extra is int c ? [.. cols, c] : cols;

    private static bool IsRowBlank(IXLWorksheet sheet, int row, params int[] cols) =>
        cols.All(c => string.IsNullOrWhiteSpace(SpreadsheetImportFileHelper.ReadCell(sheet, row, c)));

    private static void AddError(SpreadsheetImportCommitResponse response, int row, string code)
    {
        response.Errors++;
        if (response.ErrorRows.Count < SpreadsheetImportFileHelper.MaxErrorRowsReturned)
        {
            response.ErrorRows.Add(new SpreadsheetImportRowError { RowNumber = row, Code = code });
        }
    }
}
