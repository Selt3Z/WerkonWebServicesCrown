using Crown.Infrastructure.Identity;

namespace Crown.Tests;

public sealed class LoginHelpersTests
{
    [Theory]
    [InlineData(" Admin ", "admin")]
    [InlineData(null, "")]
    [InlineData("ЦИТС", "цитс")]
    public void LoginNormalizer_TrimsAndLowercases(string? raw, string expected) =>
        Assert.Equal(expected, LoginNormalizer.Normalize(raw));

    [Theory]
    [InlineData("Заказчик ООО", "zakazchikooo")]
    [InlineData("Ёлка 12", "elka12")]
    [InlineData("!!!", "zakazchik")]
    [InlineData(null, "zakazchik")]
    public void LoginTransliterator_BuildsAsciiLogin(string? name, string expected) =>
        Assert.Equal(expected, LoginTransliterator.FromDisplayName(name));
}
