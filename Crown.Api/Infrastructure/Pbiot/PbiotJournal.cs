using System.Text;
using System.Text.Json;
using ClosedXML.Excel;
using Crown.Contracts.Pbiot;
using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Time;
using Microsoft.Extensions.Options;

namespace Crown.Infrastructure.Pbiot;

/// <summary>Журнал всех завершённых попыток: по строке JSON на попытку, файл только дописывается.</summary>
public sealed class PbiotJournal
{
    private static readonly JsonSerializerOptions LineOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly AppTimeZone _time;

    public PbiotJournal(IConfiguration configuration, IOptions<AttachmentStorageOptions> attachments, AppTimeZone time)
    {
        _time = time;
        var configured = configuration["Pbiot:JournalPath"];
        _path = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(attachments.Value.RootPath, "pbiot", "journal.jsonl")
            : configured;
    }

    public void Append(PbiotResultResponse result)
    {
        var line = JsonSerializer.Serialize(result, LineOptions) + "\n";
        lock (_gate)
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.AppendAllText(_path, line, new UTF8Encoding(false));
        }
    }

    /// <summary>Новые попытки сверху.</summary>
    public List<PbiotResultResponse> ReadAll()
    {
        string[] lines;
        lock (_gate)
        {
            lines = File.Exists(_path) ? File.ReadAllLines(_path) : [];
        }

        var items = new List<PbiotResultResponse>(lines.Length);
        foreach (var line in lines)
        {
            try
            {
                if (JsonSerializer.Deserialize<PbiotResultResponse>(line, LineOptions) is { } item)
                {
                    items.Add(item);
                }
            }
            catch (JsonException)
            {
                // Оборванная строка (выключили питание во время записи) не должна ломать весь журнал.
            }
        }

        items.Reverse();
        return items;
    }

    public byte[] BuildWorkbook(IReadOnlyList<PbiotResultResponse> items)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Журнал");
        string[] headers =
        [
            "Начало", "Окончание", "ФИО", "Дата рождения", "Должность",
            "Верных", "Вопросов", "Результат", "Текстовые ответы"
        ];
        for (var c = 0; c < headers.Length; c++)
        {
            sheet.Cell(1, c + 1).Value = headers[c];
        }

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var row = i + 2;
            sheet.Cell(row, 1).Value = _time.FromUtc(item.StartedAtUtc.UtcDateTime);
            sheet.Cell(row, 2).Value = _time.FromUtc(item.FinishedAtUtc.UtcDateTime);
            sheet.Cell(row, 3).Value = item.FullName;
            sheet.Cell(row, 4).Value = item.BirthDate.ToDateTime(TimeOnly.MinValue);
            sheet.Cell(row, 5).Value = item.Position;
            sheet.Cell(row, 6).Value = item.CorrectCount;
            sheet.Cell(row, 7).Value = item.QuestionCount;
            sheet.Cell(row, 8).Value = item.Passed ? "Сдал" : "Не сдал";
            sheet.Cell(row, 8).Style.Font.FontColor = item.Passed ? XLColor.Green : XLColor.Red;
            sheet.Cell(row, 9).Value = string.Join(
                "\n\n",
                item.TextAnswers.Select(a => $"{a.Number}. {a.Question}\n{a.Answer}"));
        }

        sheet.Row(1).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1);
        sheet.Columns(1, 2).Style.DateFormat.Format = "dd.MM.yyyy HH:mm";
        sheet.Column(4).Style.DateFormat.Format = "dd.MM.yyyy";
        // Ширины задаём явно: AdjustToContents требует шрифтов, которых в Linux-образе может не быть.
        double[] widths = [17, 17, 34, 15, 32, 9, 10, 11, 70];
        for (var c = 0; c < widths.Length; c++)
        {
            sheet.Column(c + 1).Width = widths[c];
        }

        sheet.Column(9).Style.Alignment.WrapText = true;
        sheet.RangeUsed()!.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
}
