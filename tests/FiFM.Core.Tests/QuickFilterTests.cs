using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты быстрого фильтра (PNL-11).</summary>
public sealed class QuickFilterTests
{
    private static FileEntry File(string name) => new()
    {
        FullPath = "/work/" + name,
        Name = name,
        IsDirectory = false,
        Size = 10,
    };

    [Fact]
    public void Apply_EmptyQuery_ReturnsAll()
    {
        var entries = new[] { File("a.txt"), File("b.log") };
        Assert.Equal(2, QuickFilter.Apply(entries, "").Count);
        Assert.Equal(2, QuickFilter.Apply(entries, "   ").Count);
    }

    [Fact]
    public void Apply_SingleWord_SubstringCaseInsensitive()
    {
        var entries = new[] { File("Отчёт.txt"), File("plan.txt"), File("отчётный.csv") };
        var result = QuickFilter.Apply(entries, "отчёт");
        Assert.Equal(2, result.Count);
        Assert.All(result, e => Assert.Contains("отчёт", e.Name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Apply_MultipleWords_OrLogic()
    {
        var entries = new[] { File("a.txt"), File("b.log"), File("c.tmp") };
        Assert.Equal(2, QuickFilter.Apply(entries, "a.txt c.tmp").Count);
    }

    [Fact]
    public void Apply_ExcludeWord_RemovesMatches()
    {
        var entries = new[] { File("отчёт.txt"), File("отчёт-черновик.txt"), File("план.txt") };
        var result = QuickFilter.Apply(entries, "отчёт -черновик");
        Assert.Single(result);
        Assert.Equal("отчёт.txt", result[0].Name);
    }

    [Fact]
    public void Apply_PrefixMinus_AloneIsIncludeWord()
    {
        // Одиночный «-» — это слово-шаблон, а не исключение.
        var entries = new[] { File("-file"), File("x") };
        Assert.Single(QuickFilter.Apply(entries, "-"));
        Assert.Equal("-file", QuickFilter.Apply(entries, "-")[0].Name);
    }

    [Fact]
    public void Apply_SkipsParentEntry()
    {
        var entries = new[] { FileEntry.ParentEntry, File("a.txt") };
        var result = QuickFilter.Apply(entries, "");
        Assert.Single(result);
    }

    [Fact]
    public void Parse_SplitsIncludeAndExclude()
    {
        var (include, exclude) = QuickFilter.Parse("alpha beta -gamma");
        Assert.Equal(["alpha", "beta"], include);
        Assert.Equal(["gamma"], exclude);
    }

    [Fact]
    public void Parse_NullQuery_Throws() =>
        Assert.Throws<ArgumentNullException>(() => QuickFilter.Parse(null!));

    [Fact]
    public void Describe_Empty_ReportsDisabled() =>
        Assert.Equal("быстрый фильтр выключен", QuickFilter.Describe(""));

    [Fact]
    public void Describe_WithExclude_ListsBothParts()
    {
        var text = QuickFilter.Describe("отчёт -черновик");
        Assert.Contains("отчёт", text);
        Assert.Contains("черновик", text);
        Assert.Contains("без", text);
    }
}