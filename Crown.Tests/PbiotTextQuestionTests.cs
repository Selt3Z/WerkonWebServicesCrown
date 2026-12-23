using System.Text;
using Crown.Infrastructure.Pbiot;

namespace Crown.Tests;

public sealed class PbiotTextQuestionTests
{
    [Fact]
    public void Json_TextQuestion_NeedsNoOptions_AndSurvivesBankRoundTrip()
    {
        var parsed = PbiotQuestionJsonParser.Parse(Encoding.UTF8.GetBytes("""
            [
              { "question": "Выбор?", "options": ["Да", "Нет"], "correct": "A" },
              { "question": "Опишите.", "type": "text" }
            ]
            """));
        Assert.Empty(parsed.Errors);

        var path = Path.Combine(Path.GetTempPath(), "crown-pbiot-text", Guid.NewGuid().ToString("N") + ".json");
        PbiotQuestionBank.Save(path, new PbiotQuestionBank.Bank { Questions = parsed.Questions });
        var loaded = PbiotQuestionBank.Load(path);

        Assert.False(loaded.Questions[0].IsText);
        Assert.True(loaded.Questions[1].IsText);
        Assert.Empty(loaded.Questions[1].Options);
    }

    [Fact]
    public void Json_MultipleCorrect_IsKept()
    {
        var parsed = PbiotQuestionJsonParser.Parse(Encoding.UTF8.GetBytes("""
            [ { "question": "Какие?", "options": ["1", "2", "3"], "correct": ["a", "c"] } ]
            """));

        Assert.Empty(parsed.Errors);
        var question = Assert.Single(parsed.Questions);
        Assert.True(question.IsMultiple);
        Assert.Equal(["a", "c"], question.CorrectIds);
    }

    [Fact]
    public void Bank_WithOnlyTextQuestions_IsRejected()
    {
        var bank = new PbiotQuestionBank.Bank
        {
            Questions = [new() { Id = "q1", Type = PbiotQuestionBank.TextType, Text = "Опишите." }]
        };

        Assert.Throws<PbiotQuizException>(() => PbiotQuestionBank.Validate(bank));
    }
}
