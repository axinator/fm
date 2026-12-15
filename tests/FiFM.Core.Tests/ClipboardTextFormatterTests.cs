using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class ClipboardTextFormatterTests
{
    [Fact]
    public void Format_FullPaths_JoinsByNewline()
    {
        var result = ClipboardTextFormatter.Format(
            ["/a/b.txt", "/c/d.txt"],
            ClipboardTextFormat.FullPaths);

        Assert.Equal("/a/b.txt" + Environment.NewLine + "/c/d.txt", result);
    }

    [Fact]
    public void Format_Names_ExtractsLastSegment()
    {
        var result = ClipboardTextFormatter.Format(
            ["/home/user/report.pdf", "C:\\Projects\\main.cs"],
            ClipboardTextFormat.Names);

        Assert.Equal("report.pdf" + Environment.NewLine + "main.cs", result);
    }

    [Fact]
    public void Format_QuotedNames_QuotesEachName()
    {
        var result = ClipboardTextFormatter.Format(
            ["/dir/my file.txt"],
            ClipboardTextFormat.QuotedNames);

        Assert.Equal("\"my file.txt\"", result);
    }

    [Fact]
    public void Format_QuotedPaths_QuotesEachPath()
    {
        var result = ClipboardTextFormatter.Format(
            ["/dir with space/file.txt"],
            ClipboardTextFormat.QuotedPaths);

        Assert.Equal("\"/dir with space/file.txt\"", result);
    }

    [Fact]
    public void Format_Empty_Entries_Skipped()
    {
        var result = ClipboardTextFormatter.Format(
            ["/a.txt", "", "  ", "/b.txt"],
            ClipboardTextFormat.FullPaths);

        Assert.Equal("/a.txt" + Environment.NewLine + "/b.txt", result);
    }

    [Fact]
    public void Format_Empty_List_ReturnsEmptyString()
    {
        var result = ClipboardTextFormatter.Format([], ClipboardTextFormat.FullPaths);
        Assert.Equal("", result);
    }

    [Fact]
    public void Format_TrimsWhitespace()
    {
        var result = ClipboardTextFormatter.Format(
            ["  /a.txt  "],
            ClipboardTextFormat.FullPaths);

        Assert.Equal("/a.txt", result);
    }

    [Fact]
    public void ExtractName_UnixPath()
    {
        Assert.Equal("file.txt", ClipboardTextFormatter.ExtractName("/home/user/file.txt"));
    }

    [Fact]
    public void ExtractName_WindowsPath()
    {
        Assert.Equal("file.txt", ClipboardTextFormatter.ExtractName("C:\\Users\\file.txt"));
    }

    [Fact]
    public void ExtractName_TrailingSlash_Ignored()
    {
        Assert.Equal("folder", ClipboardTextFormatter.ExtractName("/path/to/folder/"));
    }

    [Fact]
    public void ExtractName_RootOnly_ReturnsAsIs()
    {
        Assert.Equal("/", ClipboardTextFormatter.ExtractName("/"));
    }

    [Fact]
    public void Quote_EscapesInternalQuotesByDoubling()
    {
        Assert.Equal("\"a \"\"b\"\" c\"", ClipboardTextFormatter.Quote("a \"b\" c"));
    }

    [Fact]
    public void Format_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() =>
            ClipboardTextFormatter.Format(null!, ClipboardTextFormat.FullPaths));
    }

    [Fact]
    public void Format_SingleEntry_NoNewline()
    {
        var result = ClipboardTextFormatter.Format(["/only.txt"], ClipboardTextFormat.FullPaths);
        Assert.DoesNotContain(Environment.NewLine, result);
    }
}