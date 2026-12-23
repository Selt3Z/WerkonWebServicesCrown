using Crown.Infrastructure.Identity;

namespace Crown.Tests;

public sealed class UserEmailTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("  ", null)]
    [InlineData("admin@local", null)]
    [InlineData("User@LOCAL", null)]
    [InlineData(" dept@example.com ", "dept@example.com")]
    public void Normalize_TreatsEmptyAndFakeLocalAsMissing(string? raw, string? expected) =>
        Assert.Equal(expected, UserEmail.Normalize(raw));

    [Theory]
    [InlineData("admin@local", true)]
    [InlineData("a@b.local", false)]
    [InlineData("ok@example.com", false)]
    [InlineData(null, false)]
    public void IsFakeLocal_DetectsLocalDomain(string? email, bool expected) =>
        Assert.Equal(expected, UserEmail.IsFakeLocal(email));

    [Theory]
    [InlineData("user@example.com", true)]
    [InlineData("user@localhost", false)]
    [InlineData("not-an-email", false)]
    [InlineData("a b@example.com", false)]
    [InlineData("user@example.com ", false)]
    public void IsValid_RequiresMailboxWithDotHost(string email, bool expected) =>
        Assert.Equal(expected, UserEmail.IsValid(email));

    [Fact]
    public void ForResponse_HidesFakeLocal()
    {
        Assert.Null(UserEmail.ForResponse("inic@local"));
        Assert.Equal("shop@example.com", UserEmail.ForResponse("shop@example.com"));
    }
}
