using Microsoft.AspNetCore.Identity;
using Crown.Contracts.Common;
using Crown.Infrastructure.Api;

namespace Crown.Tests;

public sealed class ApiErrorsTests
{
    [Fact]
    public void FromCode_SetsCodeAndCodes()
    {
        var error = ApiErrors.FromCode(ApiErrorCodes.EmailInvalid);
        Assert.Equal(ApiErrorCodes.EmailInvalid, error.Code);
        Assert.Equal([ApiErrorCodes.EmailInvalid], error.Codes);
    }

    [Fact]
    public void FromIdentityErrors_MapsKnownCodes()
    {
        var error = ApiErrors.FromIdentityErrors(
        [
            new IdentityError { Code = "DuplicateUserName", Description = "dup" },
            new IdentityError { Code = "PasswordTooShort", Description = "short" }
        ]);
        Assert.Equal(ApiErrorCodes.DuplicateUserName, error.Code);
        Assert.Contains(ApiErrorCodes.PasswordTooShort, error.Codes);
        Assert.Contains("dup", error.Message);
    }

    [Theory]
    [InlineData("Invalid time zone id.", ApiErrorCodes.InvalidTimeZone)]
    [InlineData("Invalid ignore check minutes.", ApiErrorCodes.InvalidIgnoreCheckMinutes)]
    [InlineData("Invalid ignore check interval minutes.", ApiErrorCodes.InvalidIgnoreCheckIntervalMinutes)]
    [InlineData("Unsupported currency code.", ApiErrorCodes.UnsupportedCurrency)]
    [InlineData("Logo size must be between 1 and 2.", ApiErrorCodes.InvalidLogoSize)]
    [InlineData("Порт SMTP должен быть от 1 до 65535.", "Порт SMTP должен быть от 1 до 65535.")]
    public void FromArgumentException_MapsKnownMessages(string message, string expected) =>
        Assert.Equal(expected, ApiErrors.FromArgumentException(new ArgumentException(message)).Code);
}
