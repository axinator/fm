using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// SRCH-05: тесты сервиса поиска и замены в содержимом файлов.
/// </summary>
public class FileSearchReplaceTests : TempDirFixture
{
    private FileSearchReplaceService MakeService() => new(Fs);

    [Fact]
    public void Search_FindsLiteralMatches()
    {
        var dir = MakeDir("root");
        var file = MakeFile(Path.Combine(dir, "a.txt"), "foo bar foo");

        var result = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "foo",
        }, dir);

        Assert.Equal(2, result.Count);
        Assert.All(result.Matches, m =>
        {
            Assert.Equal(file, m.Path);
            Assert.Equal("foo", m.Match);
        });
    }

    [Fact]
    public void Search_LiteralPatternNotRegex()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "axb c\na.b");

        // Без UseRegex «.» — литерал: находится только «a.b», а не «axb»
        var result = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "a.b",
        }, dir);

        Assert.Equal(1, result.Count);
        Assert.Equal("a.b", result.Matches.Single().Match);
    }

    [Fact]
    public void Search_RegexPattern_FindsByPattern()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "cat\ncot\ncut");

        var result = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "c[ao]t",
            UseRegex = true,
        }, dir);

        Assert.Equal(2, result.Count);
        Assert.Contains(result.Matches, m => m.Match == "cat");
        Assert.Contains(result.Matches, m => m.Match == "cot");
    }

    [Fact]
    public void Search_CaseSensitive_Respected()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "Hello hello");

        var insensitive = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "hello",
        }, dir);
        Assert.Equal(2, insensitive.Count);

        var sensitive = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "hello",
            CaseSensitive = true,
        }, dir);
        Assert.Equal(1, sensitive.Count);
        Assert.Equal("hello", sensitive.Matches.Single().Match);
    }

    [Fact]
    public void Search_LineNumbersAndColumns()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "one\ntwo three four");

        var result = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "three",
        }, dir);

        var m = Assert.Single(result.Matches);
        Assert.Equal(2, m.LineNumber);
        Assert.Equal(4, m.Column);
        Assert.Equal("two three four", m.Line);
    }

    [Fact]
    public void Search_MaskFiltersFiles()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "needle");
        MakeFile(Path.Combine(dir, "b.log"), "needle");

        var result = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "needle",
            FileMask = "*.txt",
        }, dir);

        Assert.Equal(1, result.Count);
        Assert.EndsWith("a.txt", result.Matches.Single().Path);
    }

    [Fact]
    public void Search_RecursesSubdirectories()
    {
        var dir = MakeDir("root");
        var sub = MakeDir(Path.Combine(dir, "sub"));
        MakeFile(Path.Combine(sub, "deep.txt"), "needle");

        var withSub = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "needle",
            Subdirectories = true,
        }, dir);
        Assert.Equal(1, withSub.Count);

        var withoutSub = MakeService().Search(new FileSearchReplaceOptions
        {
            Pattern = "needle",
            Subdirectories = false,
        }, dir);
        Assert.Equal(0, withoutSub.Count);
    }

    [Fact]
    public void Replace_LiteralReplacesAllOccurrences()
    {
        var dir = MakeDir("root");
        var file = MakeFile(Path.Combine(dir, "a.txt"), "cat cat");

        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = "cat",
            Replacement = "dog",
        }, dir);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.FilesChanged);
        Assert.Equal(2, result.Replacements);
        Assert.Equal("dog dog", Fs.ReadAllText(file));
    }

    [Fact]
    public void Replace_RegexGroups_Substitution()
    {
        var dir = MakeDir("root");
        var file = MakeFile(Path.Combine(dir, "a.txt"), "2024-01-15");

        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = @"(\d{4})-(\d{2})-(\d{2})",
            Replacement = "$3.$2.$1",
            UseRegex = true,
        }, dir);

        Assert.Equal(1, result.Replacements);
        Assert.Equal("15.01.2024", Fs.ReadAllText(file));
    }

    [Fact]
    public void Replace_NoMatches_DoesNotWrite()
    {
        var dir = MakeDir("root");
        var file = MakeFile(Path.Combine(dir, "a.txt"), "nothing here");

        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = "absent",
            Replacement = "x",
        }, dir);

        Assert.Equal(0, result.FilesChanged);
        Assert.Equal(0, result.Replacements);
        Assert.Equal("nothing here", Fs.ReadAllText(file));
    }

    [Fact]
    public void Replace_EmptyReplacement_DeletesMatches()
    {
        var dir = MakeDir("root");
        var file = MakeFile(Path.Combine(dir, "a.txt"), "abcxyz");

        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = "xyz",
            Replacement = "",
        }, dir);

        Assert.Equal(1, result.Replacements);
        Assert.Equal("abc", Fs.ReadAllText(file));
    }

    [Fact]
    public void Replace_InvalidRegex_ReturnsErrors()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "text");

        // Некорректный regex — ошибка в результатах, файлы не трогаются
        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = "[unclosed",
            UseRegex = true,
        }, dir);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Replace_MultipleFiles_CountsAll()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "x");
        MakeFile(Path.Combine(dir, "b.txt"), "x");
        MakeFile(Path.Combine(dir, "c.log"), "x");

        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = "x",
            Replacement = "y",
            FileMask = "*.txt",
        }, dir);

        Assert.Equal(2, result.FilesChanged);
        Assert.Equal(2, result.Replacements);
    }

    [Fact]
    public void Replace_ProgressCallback_ReceivesFiles()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "x");
        var seen = new List<string>();

        var result = MakeService().Replace(new FileSearchReplaceOptions
        {
            Pattern = "x",
            Replacement = "y",
        }, dir, progress: seen.Add);

        Assert.Equal(1, result.FilesChanged);
        Assert.Single(seen);
    }
}