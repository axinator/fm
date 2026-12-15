using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты текстовых функций редактора (EDIT-01).</summary>
public class EditorTextTests
{
    [Fact]
    public void Find_CaseInsensitive_FindsFirst() =>
        // «Привет» с заглавной считается совпадением — первое вхождение на 0
        Assert.Equal(0, EditorText.Find("Привет мир, привет!", "привет"));

    [Fact]
    public void Find_CaseSensitive_SecondOccurrence() =>
        Assert.Equal(12, EditorText.Find("Привет мир, привет!", "привет", caseSensitive: true));

    [Fact]
    public void Find_FromStart_SearchesAfter() =>
        Assert.Equal(12, EditorText.Find("Привет мир, привет!", "привет", start: 6, caseSensitive: true));

    [Fact]
    public void Find_NotFound_ReturnsMinusOne() =>
        Assert.Equal(-1, EditorText.Find("текст", "иголка"));

    [Fact]
    public void Find_EmptyNeedle_ReturnsMinusOne() =>
        Assert.Equal(-1, EditorText.Find("текст", string.Empty));

    [Fact]
    public void Find_StartBeyondText_ReturnsMinusOne() =>
        Assert.Equal(-1, EditorText.Find("текст", "т", start: 100));

    [Fact]
    public void FindAll_ReturnsAllOccurrences()
    {
        var result = EditorText.FindAll("раз и два и три и", "и");
        Assert.Equal([4, 10, 14, 16], result);
    }

    [Fact]
    public void FindAll_NoOverlaps_AdvancesPastMatch()
    {
        var result = EditorText.FindAll("ааа", "аа");
        Assert.Equal([0], result);
    }

    [Fact]
    public void GetLineColumn_Beginning_IsOneOne()
    {
        var (line, column) = EditorText.GetLineColumn("первая\nвторая", 0);
        Assert.Equal((1, 1), (line, column));
    }

    [Fact]
    public void GetLineColumn_AfterLf_CountsLine()
    {
        var (line, column) = EditorText.GetLineColumn("первая\nвторая", 7);
        Assert.Equal((2, 1), (line, column));
    }

    [Fact]
    public void GetLineColumn_Crlf_CountsAsOneBreak()
    {
        var (line, column) = EditorText.GetLineColumn("первая\r\nвторая", 8);
        Assert.Equal((2, 1), (line, column));
    }

    [Fact]
    public void GetLineColumn_MiddleColumn()
    {
        var (line, column) = EditorText.GetLineColumn("абвг\nдеж", 6);
        Assert.Equal((2, 2), (line, column));
    }

    [Fact]
    public void GetLineColumn_CaretClamped()
    {
        var (line, column) = EditorText.GetLineColumn("abc", 999);
        Assert.Equal((1, 4), (line, column));
        var (line2, column2) = EditorText.GetLineColumn("abc", -5);
        Assert.Equal((1, 1), (line2, column2));
    }

    [Fact]
    public void FormatLineNumbers_NumbersEachLine()
    {
        var result = EditorText.FormatLineNumbers("первая\r\nвторая\nтретья");
        Assert.Equal("первая | \nвторая | \nтретья | ", result);
    }

    [Fact]
    public void FormatLineNumbers_EmptyText_OneEmptyNumber() =>
        Assert.Equal(" | ", EditorText.FormatLineNumbers(string.Empty));

    [Fact]
    public void NullText_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => EditorText.Find(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => EditorText.FindAll(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => EditorText.GetLineColumn(null!, 0));
        Assert.Throws<ArgumentNullException>(() => EditorText.FormatLineNumbers(null!));
    }
}