using System.Text;
using Com.H.GraphAPI.Mail;

namespace Tests;

public class MailAttachmentCollectionTests
{
    [Fact]
    public void AddContent_StoresUtf8Bytes()
    {
        var attachments = new MailAttachmentCollection();
        attachments.AddContent("héllo", "note.txt");

        Assert.Single(attachments);
        Assert.Equal("note.txt", attachments[0].FileName);
        Assert.Equal(Encoding.UTF8.GetBytes("héllo"), attachments[0].Content);
    }

    [Fact]
    public void AddContent_AcceptsEmptyAndWhitespaceContent()
    {
        var attachments = new MailAttachmentCollection();

        // The old implementation rejected these outright, so an empty file could not be
        // attached at all.
        attachments.AddContent("", "empty.txt");
        attachments.AddContent("   ", "spaces.txt");

        Assert.Equal(2, attachments.Count);
    }

    [Fact]
    public void AddContent_RejectsNullContent()
    {
        var attachments = new MailAttachmentCollection();
        Assert.Throws<ArgumentNullException>(() => attachments.AddContent((string)null!, "x.txt"));
    }

    [Theory]
    [InlineData("bad/name.txt")]
    [InlineData("bad\\name.txt")]
    [InlineData("bad:name.txt")]
    [InlineData("bad\"name.txt")]
    [InlineData("bad\nname.txt")]
    [InlineData("bad*name.txt")]
    public void FileNameValidation_IsIdenticalOnEveryPlatform(string fileName)
    {
        // Path.GetInvalidFileNameChars() returns only '\0' and '/' on Unix, so validating
        // against it made the same attachment name throw on Windows and pass on Linux.
        var attachments = new MailAttachmentCollection();
        Assert.Throws<ArgumentException>(() => attachments.AddContent("x", fileName));
    }

    [Fact]
    public void Add_FromStream_ReadsEagerlySoTheCallerCanCloseIt()
    {
        var attachments = new MailAttachmentCollection();
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("streamed")))
        {
            attachments.Add(stream, "s.txt");
        }

        Assert.Equal("streamed", Encoding.UTF8.GetString(attachments[0].Content));
    }

    [Fact]
    public async Task AddAsync_FromStream_ReadsTheWholeStream()
    {
        var attachments = new MailAttachmentCollection();
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes("streamed async"));

        await attachments.AddAsync(stream, "s.txt");

        Assert.Equal("streamed async", Encoding.UTF8.GetString(attachments[0].Content));
    }

    [Fact]
    public void Add_FromFile_UsesTheFileNameByDefault()
    {
        var path = Path.Combine(Path.GetTempPath(), $"comh-graphapi-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "on disk");
        try
        {
            var attachments = new MailAttachmentCollection();
            attachments.Add(path);

            Assert.Equal(Path.GetFileName(path), attachments[0].FileName);
            Assert.Equal(path, attachments[0].FilePath);
            Assert.Equal("on disk", Encoding.UTF8.GetString(attachments[0].Content));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AddAsync_FromFile_HonoursAnOverriddenName()
    {
        var path = Path.Combine(Path.GetTempPath(), $"comh-graphapi-{Guid.NewGuid():N}.txt");
        File.WriteAllText(path, "on disk");
        try
        {
            var attachments = new MailAttachmentCollection();
            await attachments.AddAsync(path, "renamed.txt");

            Assert.Equal("renamed.txt", attachments[0].FileName);
            Assert.Equal("on disk", Encoding.UTF8.GetString(attachments[0].Content));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Add_FromMissingFile_ReportsThePathOnTheException()
    {
        var attachments = new MailAttachmentCollection();
        var missing = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.txt");

        var exception = Assert.Throws<FileNotFoundException>(() => attachments.Add(missing));

        // FileNotFoundException.FileName, not just the message — the old code passed the
        // path as the message and left FileName null.
        Assert.Equal(missing, exception.FileName);
    }

    [Fact]
    public void Remove_MatchesFileNameOrPathIgnoringCase()
    {
        var attachments = new MailAttachmentCollection();
        attachments.AddContent("a", "One.txt");
        attachments.AddContent("b", "Two.txt");

        attachments.Remove("one.TXT");

        Assert.Single(attachments);
        Assert.Equal("Two.txt", attachments[0].FileName);
    }

    [Fact]
    public void Remove_IsANoOpWhenNothingMatches()
    {
        var attachments = new MailAttachmentCollection();
        attachments.AddContent("a", "One.txt");

        attachments.Remove("absent.txt");
        attachments.Remove("");

        Assert.Single(attachments);
    }

    [Fact]
    public void Collection_IsEnumerableAndIndexable()
    {
        var attachments = new MailAttachmentCollection();
        attachments.AddContent("a", "one.txt");
        attachments.AddContent("b", "two.txt");

        Assert.Equal(new[] { "one.txt", "two.txt" }, attachments.Select(x => x.FileName));
        Assert.Equal("two.txt", attachments[1].FileName);
        Assert.Equal(2, attachments.Count);
        // Still the same underlying storage the older List property exposed.
        Assert.Equal(2, attachments.List.Count);
    }

    [Fact]
    public void TotalContentLength_SumsRawBytesBeforeBase64Expansion()
    {
        var attachments = new MailAttachmentCollection();
        attachments.AddContent(new byte[100], "a.bin");
        attachments.AddContent(new byte[250], "b.bin");

        Assert.Equal(350, attachments.TotalContentLength);
    }

    [Fact]
    public void Clear_EmptiesTheCollection()
    {
        var attachments = new MailAttachmentCollection();
        attachments.AddContent("a", "one.txt");

        attachments.Clear();

        Assert.Empty(attachments);
    }
}
