using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты описателя доступности (UI-05, этап 25): русская плюрализация,
/// описания элементов, выделения и хода операции для скринридеров.
/// </summary>
public class AccessibilityDescriberTests
{
    // ===== Плюрализация =====

    [Theory]
    [InlineData(1, "элемент")]
    [InlineData(21, "элемент")]
    [InlineData(101, "элемент")]
    [InlineData(2, "элемента")]
    [InlineData(4, "элемента")]
    [InlineData(22, "элемента")]
    [InlineData(24, "элемента")]
    [InlineData(5, "элементов")]
    [InlineData(11, "элементов")]
    [InlineData(12, "элементов")]
    [InlineData(14, "элементов")]
    [InlineData(25, "элементов")]
    [InlineData(100, "элементов")]
    [InlineData(111, "элементов")]
    [InlineData(112, "элементов")]
    [InlineData(0, "элементов")]
    public void Pluralize_RussianRules(int n, string expected) =>
        Assert.Equal(expected, AccessibilityDescriber.Pluralize(n, "элемент", "элемента", "элементов"));

    [Fact]
    public void Pluralize_Negative_UsesAbs() =>
        Assert.Equal("элемент", AccessibilityDescriber.Pluralize(-1, "элемент", "элемента", "элементов"));

    [Fact]
    public void Pluralize_CustomForms() =>
        Assert.Equal("файлов", AccessibilityDescriber.Pluralize(7, "файл", "файла", "файлов"));

    // ===== Описание элемента =====

    [Fact]
    public void DescribeEntry_File()
    {
        var entry = new FileEntry
        {
            FullPath = "/a/report.txt",
            Name = "report.txt",
            Size = 1536,
            Modified = new DateTime(2024, 5, 17, 12, 34, 0),
        };
        Assert.Equal("Файл report.txt, размер 1.5 КБ, изменён 17.05.2024 12:34",
            AccessibilityDescriber.DescribeEntry(entry));
    }

    [Fact]
    public void DescribeEntry_Directory_NoSize()
    {
        var entry = new FileEntry { FullPath = "/a/docs", Name = "docs", IsDirectory = true };
        Assert.Equal("Каталог docs", AccessibilityDescriber.DescribeEntry(entry));
    }

    [Fact]
    public void DescribeEntry_Parent()
    {
        Assert.Equal("Родительский каталог", AccessibilityDescriber.DescribeEntry(FileEntry.ParentEntry));
    }

    [Fact]
    public void DescribeEntry_Flags_Appended()
    {
        var entry = new FileEntry
        {
            FullPath = "/a/x.txt",
            Name = "x.txt",
            Size = 10,
            Attributes = FileAttributes.Hidden | FileAttributes.ReadOnly,
        };
        var text = AccessibilityDescriber.DescribeEntry(entry);
        Assert.Contains("скрытый", text);
        Assert.Contains("только чтение", text);
    }

    [Fact]
    public void DescribeEntry_ZeroSize_NoSizePart()
    {
        var entry = new FileEntry { FullPath = "/a/empty.txt", Name = "empty.txt" };
        Assert.DoesNotContain("размер", AccessibilityDescriber.DescribeEntry(entry));
    }

    [Fact]
    public void DescribeEntry_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => AccessibilityDescriber.DescribeEntry(null!));

    // ===== Описание выделения =====

    [Fact]
    public void DescribeSelection_Empty() =>
        Assert.Equal("Выделение пусто", AccessibilityDescriber.DescribeSelection(0, 10));

    [Fact]
    public void DescribeSelection_Partial() =>
        Assert.Equal("Выделено 3 элемента из 10 элементов",
            AccessibilityDescriber.DescribeSelection(3, 10));

    [Fact]
    public void DescribeSelection_AllSelected_NoTotal() =>
        Assert.Equal("Выделено 1 элемент", AccessibilityDescriber.DescribeSelection(1, 1));

    [Fact]
    public void DescribeSelection_Pluralized() =>
        Assert.Equal("Выделено 5 элементов из 12 элементов",
            AccessibilityDescriber.DescribeSelection(5, 12));

    // ===== Описание хода операции =====

    [Fact]
    public void DescribeProgress_WithTotal() =>
        Assert.Equal("Копирование: 45 процентов, обработано 90 из 200 элементов",
            AccessibilityDescriber.DescribeProgress("Копирование", 90, 200));

    [Fact]
    public void DescribeProgress_WithoutTotal() =>
        Assert.Equal("Удаление: обработано 7 элементов",
            AccessibilityDescriber.DescribeProgress("Удаление", 7, 0));

    [Fact]
    public void DescribeProgress_Percent_CappedAt100() =>
        Assert.StartsWith("Перенос: 100 процентов", AccessibilityDescriber.DescribeProgress("Перенос", 250, 200));

    [Fact]
    public void DescribeProgress_EmptyName_Throws() =>
        Assert.Throws<ArgumentException>(() => AccessibilityDescriber.DescribeProgress(" ", 1, 2));

    [Fact]
    public void DescribeProgress_NegativeCounts_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AccessibilityDescriber.DescribeProgress("Копирование", -1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AccessibilityDescriber.DescribeProgress("Копирование", 1, -2));
    }
}