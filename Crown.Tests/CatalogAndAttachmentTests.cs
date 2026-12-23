using Crown.Infrastructure.Attachments;
using Crown.Infrastructure.Documentation;
using Crown.Infrastructure.Identity;
using Crown.Infrastructure.Import;

namespace Crown.Tests;

public sealed class CatalogAndAttachmentTests
{
    [Theory]
    [InlineData("  Ёлка   пункт ", "елка пункт")]
    [InlineData(null, "")]
    public void CatalogTextLookup_NormKey_FoldsYoAndSpaces(string? text, string expected) =>
        Assert.Equal(expected, CatalogTextLookup.NormKey(text));

    [Fact]
    public void CatalogLinesImportHelper_NormKey_LowercasesAndFoldsYo() =>
        Assert.Equal("елка работа", CatalogLinesImportHelper.NormKey("  Ёлка   работа "));

    [Theory]
    [InlineData(" отчёт 1 ", "отчёт_1")]
    [InlineData("", "unknown")]
    [InlineData("   ", "unknown")]
    [InlineData("..", "unknown")]
    [InlineData(".", "unknown")]
    public void SanitizeFolderSegment_ReplacesSpaces(string name, string expected) =>
        Assert.Equal(expected, AttachmentStorageService.SanitizeFolderSegment(name));

    [Fact]
    public void SanitizeFileNamePublic_StripsPath()
    {
        Assert.Equal("act.xlsx", AttachmentStorageService.SanitizeFileNamePublic(@"C:\tmp\act.xlsx"));
        Assert.Equal("file.bin", AttachmentStorageService.SanitizeFileNamePublic("   "));
    }

    [Fact]
    public void ResolveFolderKey_PrefersSanitizedLogin()
    {
        var user = new ApplicationUser { Id = Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee"), UserName = "bpo 1" };
        Assert.Equal("bpo_1", DocumentationInboxSyncService.ResolveFolderKey(user));
    }
}
