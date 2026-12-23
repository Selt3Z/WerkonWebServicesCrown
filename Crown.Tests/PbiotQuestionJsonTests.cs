using System.Text;
using Crown.Infrastructure.Import;
using Crown.Infrastructure.Pbiot;

namespace Crown.Tests;

public sealed class PbiotQuestionJsonTests
{
    [Fact]
    public void Parse_AcceptsNativeBankFormat_WithBom()
    {
        const string json = """
            {"title":"Свой тест","questions":[
              {"id":"x1","text":"Вопрос?","options":[{"id":"y","text":"Да"},{"id":"n","text":"Нет"}],"correctOptionId":"n"}
            ]}
            """;

        var result = PbiotQuestionJsonParser.Parse([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(json)]);

        Assert.Empty(result.Errors);
        Assert.Equal("Свой тест", result.Title);
        var question = Assert.Single(result.Questions);
        Assert.Equal("x1", question.Id);
        Assert.Equal("n", question.CorrectOptionId);
    }

    [Theory]
    [InlineData("\"B\"")]
    [InlineData("2")]
    [InlineData("\"Нет\"")]
    public void Parse_AcceptsSimpleArray(string correct)
    {
        var json = "[{\"question\":\"Вопрос?\",\"options\":[\"Да\",\"Нет\"],\"correct\":" + correct + "}]";

        var result = PbiotQuestionJsonParser.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Empty(result.Errors);
        var question = Assert.Single(result.Questions);
        Assert.Equal("q1", question.Id);
        Assert.Equal("b", question.CorrectOptionId);
    }

    [Fact]
    public void Parse_ReportsBrokenQuestionsByNumber()
    {
        const string json = """
            [
              {"options":["Да","Нет"],"correct":"A"},
              {"question":"Один вариант?","options":["Да"],"correct":"A"},
              {"question":"Без ответа?","options":["Да","Нет"]},
              {"question":"Чужой ответ?","options":["Да","Нет"],"correct":"Z"}
            ]
            """;

        var result = PbiotQuestionJsonParser.Parse(Encoding.UTF8.GetBytes(json));

        Assert.Empty(result.Questions);
        Assert.Equal(
            ["question_required", "options_required", "correct_required", "correct_unknown"],
            result.Errors.Select(e => e.Code));
        Assert.Equal([1, 2, 3, 4], result.Errors.Select(e => e.RowNumber));
    }

    [Theory]
    [InlineData("не json")]
    [InlineData("{\"items\":[]}")]
    [InlineData("42")]
    public void Parse_RejectsWrongShape(string json)
    {
        var ex = Assert.Throws<SpreadsheetImportException>(
            () => PbiotQuestionJsonParser.Parse(Encoding.UTF8.GetBytes(json)));
        Assert.Equal("pbiot_import_invalid_json", ex.Code);
    }

    [Fact]
    public void Parse_RejectsNonUtf8()
    {
        // «Да» в cp1251 — невалидная последовательность для UTF-8.
        byte[] data = [(byte)'[', (byte)'"', 0xC4, 0xE0, (byte)'"', (byte)']'];

        var ex = Assert.Throws<SpreadsheetImportException>(() => PbiotQuestionJsonParser.Parse(data));
        Assert.Equal("pbiot_import_invalid_json", ex.Code);
    }
}
