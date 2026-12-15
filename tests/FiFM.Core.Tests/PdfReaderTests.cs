using System.Text;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты разбора PDF (VIEW-05).</summary>
public class PdfReaderTests
{
    private static byte[] MakePdf(string body) => Encoding.Latin1.GetBytes("%PDF-1.7\n" + body);

    [Fact]
    public void ReadVersion_ValidHeader()
    {
        var data = Encoding.Latin1.GetBytes("%PDF-1.4 rest");
        Assert.Equal("1.4", PdfReader.ReadVersion(data));
    }

    [Fact]
    public void ReadVersion_NotPdf_ReturnsNull()
    {
        Assert.Null(PdfReader.ReadVersion(Encoding.Latin1.GetBytes("not a pdf")));
    }

    [Fact]
    public void ReadVersion_TooShort_ReturnsNull()
    {
        Assert.Null(PdfReader.ReadVersion(Encoding.Latin1.GetBytes("%PD")));
    }

    [Fact]
    public void CountPages_CountsOnlyPages()
    {
        var data = MakePdf("/Type /Page\n/Type /Pages\n/Type /Page\n");
        Assert.Equal(2, PdfReader.CountPages(data));
    }

    [Fact]
    public void CountPages_NoPages_Zero()
    {
        var data = MakePdf("just content");
        Assert.Equal(0, PdfReader.CountPages(data));
    }

    [Fact]
    public void ExtractText_SimpleTj()
    {
        var data = MakePdf("BT (Hello PDF) Tj ET");
        Assert.Contains("Hello PDF", PdfReader.ExtractText(data));
    }

    [Fact]
    public void ExtractText_MultipleLines()
    {
        var data = MakePdf("(first) Tj\n(second) Tj\n");
        var text = PdfReader.ExtractText(data);
        Assert.Contains("first", text);
        Assert.Contains("second", text);
    }

    [Fact]
    public void ExtractText_EscapedParenSkipped()
    {
        var data = MakePdf("(a\\)b) Tj");
        var text = PdfReader.ExtractText(data);
        Assert.Contains("a\\)b", text);
    }

    [Fact]
    public void ExtractText_NoOperators_Empty()
    {
        var data = MakePdf("no text operators here");
        Assert.Equal(string.Empty, PdfReader.ExtractText(data));
    }

    [Fact]
    public void Analyze_Full()
    {
        var data = MakePdf("/Type /Page\n(Hi) Tj\n");
        var info = PdfReader.Analyze(data);
        Assert.True(info.HeaderOk);
        Assert.Equal("1.7", info.VersionText);
        Assert.Equal(1, info.PageCount);
        Assert.Contains("Hi", info.TextPreview);
    }

    [Fact]
    public void Analyze_NotPdf_HeaderFalse()
    {
        var info = PdfReader.Analyze(Encoding.Latin1.GetBytes("garbage"));
        Assert.False(info.HeaderOk);
        Assert.Equal(string.Empty, info.VersionText);
    }

    [Fact]
    public void ExtractText_MaxChars_Respected()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < 1000; i++) sb.Append("(line ").Append(i).Append(") Tj ");
        var data = MakePdf(sb.ToString());
        var text = PdfReader.ExtractText(data, maxChars: 50);
        Assert.True(text.Length <= 60); // строки добавляются с \n, допуск на последнюю
    }
}
