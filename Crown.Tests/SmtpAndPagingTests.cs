using Crown.Infrastructure.Import;
using Crown.Infrastructure.Mail;
using Crown.Infrastructure.Persistence;

namespace Crown.Tests;

public sealed class SmtpAndPagingTests
{
    [Fact]
    public void SmtpRuntimeSettings_RequiresHostFromPassword()
    {
        Assert.False(new SmtpRuntimeSettings { Host = "smtp", From = "a@b.c" }.IsConfigured);
        Assert.True(new SmtpRuntimeSettings
        {
            Host = "smtp.yandex.ru",
            Port = 465,
            From = "box@yandex.ru",
            Password = "secret"
        }.IsConfigured);
        Assert.False(new SmtpRuntimeSettings
        {
            Host = "smtp.yandex.ru",
            Port = 0,
            From = "box@yandex.ru",
            Password = "secret"
        }.IsConfigured);
    }

    [Theory]
    [InlineData(null, null, 0, 30)]
    [InlineData(-5, 0, 0, 1)]
    [InlineData(10, 9999, 10, 500)]
    public void NormalizePaging_Clamps(int? skip, int? take, int expectedSkip, int expectedTake)
    {
        var (s, t) = QueryPagingExtensions.NormalizePaging(skip, take);
        Assert.Equal(expectedSkip, s);
        Assert.Equal(expectedTake, t);
    }

    [Theory]
    [InlineData(null, null, 50, 0)]
    [InlineData(0, -1, 50, 0)]
    [InlineData(500, 12, 200, 12)]
    public void CatalogItemsQuery_ClampPage(int? take, int? skip, int expectedTake, int expectedSkip)
    {
        var (t, s) = CatalogItemsQuery.ClampPage(take, skip);
        Assert.Equal(expectedTake, t);
        Assert.Equal(expectedSkip, s);
    }
}
