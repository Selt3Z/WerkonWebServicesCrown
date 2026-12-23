using System.Text;
using System.Text.Json;
using Crown.Contracts.Common;
using Crown.Contracts.Import;
using Crown.Infrastructure.Import;

namespace Crown.Infrastructure.Pbiot;

/// <summary>
/// Разбор JSON-банка вопросов. Принимает формат штатного questions.json
/// и упрощённый: массив вопросов, варианты строками, верный ответ в поле correct.
/// </summary>
public static class PbiotQuestionJsonParser
{
    public sealed class Result
    {
        public string? Title { get; set; }

        public int TotalRows { get; set; }

        public List<PbiotQuestionBank.Question> Questions { get; } = [];

        public List<SpreadsheetImportRowError> Errors { get; } = [];
    }

    public static Result Parse(byte[] data)
    {
        using var document = ReadDocument(data);
        var root = document.RootElement;
        var result = new Result();

        JsonElement questions;
        if (root.ValueKind == JsonValueKind.Array)
        {
            questions = root;
        }
        else if (root.ValueKind == JsonValueKind.Object
            && TryGet(root, "questions", out questions)
            && questions.ValueKind == JsonValueKind.Array)
        {
            result.Title = ReadString(root, "title");
        }
        else
        {
            throw new SpreadsheetImportException(ApiErrorCodes.PbiotImportInvalidJson);
        }

        var count = questions.GetArrayLength();
        if (count == 0)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportNoData);
        }

        if (count > SpreadsheetImportFileHelper.MaxDataRows)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.SpreadsheetImportTooManyRows);
        }

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in questions.EnumerateArray())
        {
            result.TotalRows++;
            var errorCode = TryReadQuestion(item, result.Questions.Count + 1, out var question, out var detail);
            if (errorCode is null && !seenIds.Add(question!.Id))
            {
                errorCode = PbiotQuestionImportService.RowErrorDuplicateId;
                detail = question.Id;
            }

            if (errorCode is not null)
            {
                result.Errors.Add(new SpreadsheetImportRowError
                {
                    // Для JSON это порядковый номер вопроса в массиве.
                    RowNumber = result.TotalRows,
                    Code = errorCode,
                    Detail = detail
                });
                continue;
            }

            result.Questions.Add(question!);
        }

        return result;
    }

    private static JsonDocument ReadDocument(byte[] data)
    {
        try
        {
            // Строгий UTF-8: файл в cp1251 должен упасть с ошибкой, а не загрузиться кракозябрами.
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data).TrimStart('\uFEFF');
            return JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
        }
        catch (Exception ex) when (ex is DecoderFallbackException or JsonException)
        {
            throw new SpreadsheetImportException(ApiErrorCodes.PbiotImportInvalidJson);
        }
    }

    private static string? TryReadQuestion(
        JsonElement item,
        int number,
        out PbiotQuestionBank.Question? question,
        out string? detail)
    {
        question = null;
        detail = null;

        if (item.ValueKind != JsonValueKind.Object)
        {
            return PbiotQuestionImportService.RowErrorQuestionRequired;
        }

        var text = ReadString(item, "text") ?? ReadString(item, "question");
        if (string.IsNullOrWhiteSpace(text))
        {
            return PbiotQuestionImportService.RowErrorQuestionRequired;
        }

        if (string.Equals(ReadString(item, "type"), PbiotQuestionBank.TextType, StringComparison.OrdinalIgnoreCase))
        {
            var textId = ReadString(item, "id");
            question = new PbiotQuestionBank.Question
            {
                Id = string.IsNullOrWhiteSpace(textId) ? "q" + number : textId,
                Type = PbiotQuestionBank.TextType,
                Text = text
            };
            return null;
        }

        if (!TryGet(item, "options", out var rawOptions) || rawOptions.ValueKind != JsonValueKind.Array)
        {
            return PbiotQuestionImportService.RowErrorOptionsRequired;
        }

        var options = new List<PbiotQuestionBank.Option>();
        var optionIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in rawOptions.EnumerateArray())
        {
            var isObject = raw.ValueKind == JsonValueKind.Object;
            var optionText = isObject ? ReadString(raw, "text") : ReadScalar(raw);
            var optionId = isObject ? ReadString(raw, "id") : null;
            if (string.IsNullOrWhiteSpace(optionId))
            {
                optionId = ((char)('a' + options.Count)).ToString();
            }

            if (string.IsNullOrWhiteSpace(optionText)
                || !optionIds.Add(optionId)
                || options.Count >= PbiotQuestionImportService.MaxOptionColumns)
            {
                return PbiotQuestionImportService.RowErrorOptionsRequired;
            }

            options.Add(new PbiotQuestionBank.Option { Id = optionId, Text = optionText });
        }

        if (options.Count < 2)
        {
            return PbiotQuestionImportService.RowErrorOptionsRequired;
        }

        // Несколько верных: "correctOptionIds": [...] или массив в "correct".
        if ((TryGet(item, "correctOptionIds", out var many) || TryGet(item, "correct", out many))
            && many.ValueKind == JsonValueKind.Array)
        {
            var ids = new List<string>();
            foreach (var raw in many.EnumerateArray())
            {
                var value = ReadScalar(raw);
                var match = options.FirstOrDefault(o => string.Equals(o.Id, value, StringComparison.OrdinalIgnoreCase))?.Id;
                if (match is null || ids.Contains(match))
                {
                    detail = value;
                    return PbiotQuestionImportService.RowErrorCorrectUnknown;
                }

                ids.Add(match);
            }

            if (ids.Count == 0)
            {
                return PbiotQuestionImportService.RowErrorCorrectRequired;
            }

            var multiId = ReadString(item, "id");
            question = new PbiotQuestionBank.Question
            {
                Id = string.IsNullOrWhiteSpace(multiId) ? "q" + number : multiId,
                Text = text,
                Options = options,
                CorrectOptionId = ids.Count == 1 ? ids[0] : string.Empty,
                CorrectOptionIds = ids.Count > 1 ? ids : null
            };
            return null;
        }

        var byId = ReadString(item, "correctOptionId");
        var correct = byId ?? ReadString(item, "correct");
        if (string.IsNullOrWhiteSpace(correct))
        {
            return PbiotQuestionImportService.RowErrorCorrectRequired;
        }

        // Сначала точное совпадение с id варианта, потом буква / номер / текст.
        var correctId = byId is null
            ? null
            : options.FirstOrDefault(o => string.Equals(o.Id, byId, StringComparison.OrdinalIgnoreCase))?.Id;
        if (correctId is null)
        {
            var texts = options.Select(o => o.Text).ToList();
            var positional = options
                .Select((o, i) => new PbiotQuestionBank.Option { Id = ((char)('a' + i)).ToString(), Text = o.Text })
                .ToList();
            if (!PbiotQuestionImportService.TryResolveCorrect(correct, texts, positional, out var slot))
            {
                detail = correct;
                return PbiotQuestionImportService.RowErrorCorrectUnknown;
            }

            correctId = options[slot[0] - 'a'].Id;
        }

        var id = ReadString(item, "id");
        question = new PbiotQuestionBank.Question
        {
            Id = string.IsNullOrWhiteSpace(id) ? "q" + number : id,
            Text = text,
            Options = options,
            CorrectOptionId = correctId
        };
        return null;
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? ReadString(JsonElement element, string name) =>
        TryGet(element, name, out var value) ? ReadScalar(value) : null;

    private static string? ReadScalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString()?.Trim(),
        JsonValueKind.Number => value.GetRawText(),
        _ => null
    };
}
