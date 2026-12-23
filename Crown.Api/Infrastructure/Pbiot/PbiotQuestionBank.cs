using System.Text.Json;
using System.Text.Json.Serialization;

namespace Crown.Infrastructure.Pbiot;

/// <summary>Банк вопросов ПБиОТ на диске. В JSON верные ответы хранятся, в браузер не отдаются.</summary>
public static class PbiotQuestionBank
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public static Bank Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new PbiotQuizException(Crown.Contracts.Common.ApiErrorCodes.PbiotBankInvalid);
        }

        Bank? bank;
        try
        {
            bank = JsonSerializer.Deserialize<Bank>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException)
        {
            throw new PbiotQuizException(Crown.Contracts.Common.ApiErrorCodes.PbiotBankInvalid);
        }

        Validate(bank);
        return bank!;
    }

    public static void Save(string path, Bank bank)
    {
        Validate(bank);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        // Пишем во временный файл, чтобы обрыв записи не оставил битый банк.
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(bank, JsonOptions));
        File.Copy(tmp, path, overwrite: true);
        File.Delete(tmp);
    }

    public static void Validate(Bank? bank)
    {
        if (bank is null || bank.Questions.Count == 0)
        {
            throw new PbiotQuizException(Crown.Contracts.Common.ApiErrorCodes.PbiotBankInvalid);
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var question in bank.Questions)
        {
            if (string.IsNullOrWhiteSpace(question.Id)
                || string.IsNullOrWhiteSpace(question.Text)
                // У текстового вопроса вариантов нет, его проверяет проктор.
                || (!question.IsText && (question.Options.Count < 2
                    || question.CorrectIds.Count == 0
                    || question.CorrectIds.Any(id => question.Options.All(o => o.Id != id))))
                || !ids.Add(question.Id))
            {
                throw new PbiotQuizException(Crown.Contracts.Common.ApiErrorCodes.PbiotBankInvalid);
            }

            if (question.Options.Any(o => string.IsNullOrWhiteSpace(o.Id) || string.IsNullOrWhiteSpace(o.Text)))
            {
                throw new PbiotQuizException(Crown.Contracts.Common.ApiErrorCodes.PbiotBankInvalid);
            }
        }

        // Без вопросов с вариантами считать «Сдал / Не сдал» не из чего.
        if (bank.Questions.All(q => q.IsText))
        {
            throw new PbiotQuizException(Crown.Contracts.Common.ApiErrorCodes.PbiotBankInvalid);
        }
    }

    public sealed class Bank
    {
        public string Title { get; set; } = "Тестирование ПБиОТ";

        public List<Question> Questions { get; set; } = [];
    }

    public const string TextType = "text";

    public sealed class Question
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Type { get; set; }

        [JsonIgnore]
        public bool IsText => string.Equals(Type, TextType, StringComparison.OrdinalIgnoreCase);

        public string Id { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;

        public List<Option> Options { get; set; } = [];

        public string CorrectOptionId { get; set; } = string.Empty;

        /// <summary>Заполняется вместо CorrectOptionId, когда верных вариантов несколько.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<string>? CorrectOptionIds { get; set; }

        [JsonIgnore]
        public bool IsMultiple => CorrectOptionIds is { Count: > 1 };

        [JsonIgnore]
        public IReadOnlyList<string> CorrectIds => CorrectOptionIds is { Count: > 0 }
            ? CorrectOptionIds
            : string.IsNullOrEmpty(CorrectOptionId) ? [] : [CorrectOptionId];
    }

    public sealed class Option
    {
        public string Id { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;
    }
}
