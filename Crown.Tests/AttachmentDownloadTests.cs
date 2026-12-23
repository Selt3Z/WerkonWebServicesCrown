using Crown.Infrastructure.Attachments;

namespace Crown.Tests;

public sealed class AttachmentDownloadTests
{
    [Theory]
    [InlineData("act.pdf", "application/pdf", true)]
    [InlineData("shot.png", "image/png", true)]
    [InlineData("note.txt", "text/plain", true)]
    [InlineData("page.html", "application/octet-stream", false)]
    [InlineData("icon.svg", "application/octet-stream", false)]
    [InlineData("script.js", "application/octet-stream", false)]
    public void Resolve_AndInlinePolicy(string fileName, string expectedType, bool inline)
    {
        Assert.Equal(expectedType, AttachmentDownload.ResolveContentType(fileName));
        Assert.Equal(inline, AttachmentDownload.CanServeInline(fileName));
    }
}
