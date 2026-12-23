using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Import;

namespace Crown.Infrastructure.Pbiot;

/// <summary>Импорт вопросов ПБиОТ из xlsx: админ сам выбирает столбцы вопроса, вариантов и верного ответа.</summary>
public sealed class PbiotQuestionImportService(PbiotQuizService quiz)
{
    public const int MaxOptionColumns = 8;
    public const string RowErrorQuestionRequired = "question_required";
    public const string RowErrorOptionsRequired = "options_required";
    public const string RowErrorCorrectRequired = "correct_required";
    public const string RowErrorCorrectUnknown = "correct_unknown";
    public const string RowErrorDuplicateId = "duplicate_id";

    public SpreadsheetImportPreviewResponse Preview(byte[] data, string? fileName) =>
        SpreadsheetImportFileHelper.Preview(data, fileName);

    public SpreadsheetImportAnalyzeResponse Analyze(PbiotQuestionImportRequest request)
    {
        var parsed = Parse(request);
        return new SpreadsheetImportAnalyzeResponse
        {
            TotalRows = parsed.TotalRows,
            OkRows = parsed.Questions.Count,
            Errors = parsed.Errors.Count,
            SampleErrors = parsed.Errors.Take(SpreadsheetImportFileHelper.MaxErrorRowsReturned).ToList()
        };
    }

    public PbiotQuestionImportCommitResponse Commit(PbiotQuestionImportRequest request)
    {
        var parsed = Parse(request);
        if (parsed.Questions.Count == 0 || parsed.Errors.Count > 0)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.PbiotImportHasErrors);
        }

        if (parsed.Questions.All(q => q.IsText))
        {
            throw new SpreadsheetImportException(ApiErrorCodes.PbiotImportNeedsChoice);
        }

        if (quiz.HasActiveAttempt())
        {
            throw new PbiotQuizException(ApiErrorCodes.PbiotAttemptInProgress);
        }

        quiz.ReplaceBank(new PbiotQuestionBank.Bank
        {
            Title = string.IsNullOrWhiteSpace(parsed.Title) ? "Тестирование ПБиОТ" : parsed.Title,
            Questions = parsed.Questions
        });

        return new PbiotQuestionImportCommitResponse { QuestionCount = parsed.Questions.Count };
    }

    private static ParseResult Parse(PbiotQuestionImportRequest request)
    {
        var data = SpreadsheetImportFileHelper.DecodeBase64(request.FileBase64);
        if (request.IsJson)
        {
            var json = PbiotQuestionJsonParser.Parse(data);
            var fromJson = new ParseResult { Title = json.Title, TotalRows = json.TotalRows };
            fromJson.Questions.AddRange(json.Questions);
            fromJson.Errors.AddRange(json.Errors);
            return fromJson;
        }

        SpreadsheetImportFileHelper.ValidateFile(data, fileName: null);

        using var workbook = SpreadsheetImportFileHelper.OpenWorkbook(data);
        var sheet = workbook.Worksheets.First();
        var (lastRow, lastColumn) = SpreadsheetImportFileHelper.GetUsedBounds(sheet);

        var questionCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.QuestionColumn, lastColumn);
        var correctCol = SpreadsheetImportFileHelper.RequireExcelColumn(request.CorrectColumn, lastColumn);
        var idCol = SpreadsheetImportFileHelper.ToExcelColumn(request.IdColumn, lastColumn);

        var optionCols = (request.OptionColumns ?? [])
            .Where(c => c.HasValue)
            .Select(c => SpreadsheetImportFileHelper.RequireExcelColumn(c, lastColumn))
            .ToList();

        if (optionCols.Count < 2 || optionCols.Count > MaxOptionColumns)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        var mapped = new List<int> { questionCol, correctCol };
        mapped.AddRange(optionCols);
        if (idCol is int idMapped)
        {
            mapped.Add(idMapped);
        }

        if (mapped.Distinct().Count() != mapped.Count)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportMappingRequired);
        }

        var result = new ParseResult();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);

        for (var row = 2; row <= lastRow; row++)
        {
            var questionText = SpreadsheetImportFileHelper.ReadCell(sheet, row, questionCol).Trim();
            var correctRaw = SpreadsheetImportFileHelper.ReadCell(sheet, row, correctCol).Trim();
            var optionTexts = optionCols
                .Select(col => SpreadsheetImportFileHelper.ReadCell(sheet, row, col).Trim())
                .ToList();

            if (string.IsNullOrWhiteSpace(questionText)
                && string.IsNullOrWhiteSpace(correctRaw)
                && optionTexts.All(string.IsNullOrWhiteSpace)
                && (idCol is null || string.IsNullOrWhiteSpace(SpreadsheetImportFileHelper.ReadCell(sheet, row, idCol.Value))))
            {
                continue;
            }

            result.TotalRows++;

            if (string.IsNullOrWhiteSpace(questionText))
            {
                result.Errors.Add(Error(row, RowErrorQuestionRequired, null));
                continue;
            }

            var options = new List<PbiotQuestionBank.Option>();
            for (var i = 0; i < optionTexts.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(optionTexts[i]))
                {
                    continue;
                }

                options.Add(new PbiotQuestionBank.Option
                {
                    Id = OptionId(i),
                    Text = optionTexts[i]
                });
            }

            // Пустые варианты + «текст» в столбце верного ответа = вопрос со свободным ответом.
            var isText = options.Count == 0 && NormalizeAnswer(correctRaw) is "текст" or "text";
            if (!isText && options.Count < 2)
            {
                result.Errors.Add(Error(row, RowErrorOptionsRequired, null));
                continue;
            }

            if (string.IsNullOrWhiteSpace(correctRaw))
            {
                result.Errors.Add(Error(row, RowErrorCorrectRequired, null));
                continue;
            }

            var correctId = string.Empty;
            if (!isText && !TryResolveCorrect(correctRaw, optionTexts, options, out correctId))
            {
                result.Errors.Add(Error(row, RowErrorCorrectUnknown, correctRaw));
                continue;
            }

            var id = idCol is int idExcel
                ? SpreadsheetImportFileHelper.ReadCell(sheet, row, idExcel).Trim()
                : string.Empty;
            if (string.IsNullOrWhiteSpace(id))
            {
                id = "q" + (result.Questions.Count + 1);
            }

            if (!seenIds.Add(id))
            {
                result.Errors.Add(Error(row, RowErrorDuplicateId, id));
                continue;
            }

            result.Questions.Add(new PbiotQuestionBank.Question
            {
                Id = id,
                Type = isText ? PbiotQuestionBank.TextType : null,
                Text = questionText,
                Options = options,
                CorrectOptionId = correctId
            });
        }

        return result;
    }

    /// <summary>
    /// Верный ответ: буква A–H / А–З, номер 1–8 по порядку выбранных столбцов, либо полный текст варианта.
    /// Пустой столбец варианта в строке букву не сдвигает: C — это третий выбранный столбец.
    /// </summary>
    public static bool TryResolveCorrect(
        string raw,
        IReadOnlyList<string> optionTextsByColumn,
        IReadOnlyList<PbiotQuestionBank.Option> options,
        out string correctId)
    {
        correctId = string.Empty;
        var value = NormalizeAnswer(raw);
        if (value.Length == 0)
        {
            return false;
        }

        if (TryLetterIndex(value, out var letterIndex)
            && letterIndex >= 0
            && letterIndex < optionTextsByColumn.Count
            && !string.IsNullOrWhiteSpace(optionTextsByColumn[letterIndex]))
        {
            correctId = OptionId(letterIndex);
            return HasOption(options, correctId);
        }

        if (int.TryParse(value, out var number)
            && number >= 1
            && number <= optionTextsByColumn.Count
            && !string.IsNullOrWhiteSpace(optionTextsByColumn[number - 1]))
        {
            correctId = OptionId(number - 1);
            return HasOption(options, correctId);
        }

        var byText = options
            .Where(o => string.Equals(NormalizeAnswer(o.Text), value, StringComparison.Ordinal))
            .ToList();
        if (byText.Count == 1)
        {
            correctId = byText[0].Id;
            return true;
        }

        return false;
    }

    private static bool TryLetterIndex(string value, out int index)
    {
        index = -1;
        if (value.Length != 1)
        {
            return false;
        }

        var ch = value[0];
        if (ch is >= 'a' and <= 'h')
        {
            index = ch - 'a';
            return true;
        }

        // Кириллица: А Б В Г Д Е Ж З — те же слоты, что A–H.
        const string cyr = "абвгдежз";
        var cyrIndex = cyr.IndexOf(ch);
        if (cyrIndex >= 0)
        {
            index = cyrIndex;
            return true;
        }

        return false;
    }

    private static string NormalizeAnswer(string raw)
    {
        var value = (raw ?? string.Empty).Trim().ToLowerInvariant();
        value = value.Replace("вариант", string.Empty, StringComparison.Ordinal)
            .Replace("ответ", string.Empty, StringComparison.Ordinal)
            .Trim();
        if (value.StartsWith('(') && value.EndsWith(')') && value.Length >= 3)
        {
            value = value[1..^1].Trim();
        }

        if (value.Length >= 2 && (value[1] is ')' or '.' or ':' or '-'))
        {
            value = value[0].ToString();
        }

        return value;
    }

    private static bool HasOption(IReadOnlyList<PbiotQuestionBank.Option> options, string id)
    {
        foreach (var option in options)
        {
            if (option.Id == id)
            {
                return true;
            }
        }

        return false;
    }

    private static string OptionId(int zeroBasedIndex) => ((char)('a' + zeroBasedIndex)).ToString();

    private static SpreadsheetImportRowError Error(int row, string code, string? detail) => new()
    {
        RowNumber = row,
        Code = code,
        Detail = detail
    };

    private sealed class ParseResult
    {
        public string? Title { get; set; }

        public int TotalRows { get; set; }

        public List<PbiotQuestionBank.Question> Questions { get; } = [];

        public List<SpreadsheetImportRowError> Errors { get; } = [];
    }
}
