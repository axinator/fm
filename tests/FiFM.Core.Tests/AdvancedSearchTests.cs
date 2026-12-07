using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты расширенного поиска (этап 10): regex-маски, поиск по содержимому,
/// поиск дубликатов (размер → частичный хеш → полное сравнение).
/// </summary>
public class AdvancedSearchTests : TempDirFixture
{
    private static readonly AdvancedSearchService Service = new(new RealFileSystem());

    // ─── Поиск по имени (маска / regex) ─────────────────────────────────

    [Fact]
    public void SearchByName_Mask_FindsMatchingFiles_Recursively()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"), "1");
        MakeFile(Path.Combine("root", "sub", "b.txt"), "2");
        MakeFile(Path.Combine("root", "sub", "c.log"), "3");

        var result = Service.Search(root, new AdvancedSearchOptions { Mask = "*.txt" });

        Assert.Equal(2, result.Hits.Count);
        Assert.Contains(result.Hits, h => h.Entry.Name == "a.txt");
        Assert.Contains(result.Hits, h => h.Entry.Name == "b.txt");
    }

    [Fact]
    public void SearchByName_Regex_MatchesPattern()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "file1.txt"));
        MakeFile(Path.Combine("root", "file42.txt"));
        MakeFile(Path.Combine("root", "fileA.txt")); // не под regex

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = @"file\d+\.txt",
            UseRegex = true,
        });

        Assert.Equal(2, result.Hits.Count);
        Assert.Contains(result.Hits, h => h.Entry.Name == "file1.txt");
        Assert.Contains(result.Hits, h => h.Entry.Name == "file42.txt");
    }

    [Fact]
    public void SearchByName_Regex_CaseSensitivity()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "Report.txt"));

        var insensitive = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = @"^report\.txt$",
            UseRegex = true,
        });
        Assert.Single(insensitive.Hits);

        var sensitive = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = @"^report\.txt$",
            UseRegex = true,
            CaseSensitive = true,
        });
        Assert.Empty(sensitive.Hits);
    }

    [Fact]
    public void SearchByName_InvalidRegex_ThrowsArgumentException()
    {
        var root = MakeDir("root");
        Assert.Throws<ArgumentException>(() =>
            Service.Search(root, new AdvancedSearchOptions { Mask = "[unclosed", UseRegex = true }));
    }

    [Fact]
    public void SearchByName_NoSubdirectories_StaysInRoot()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"));
        MakeFile(Path.Combine("root", "sub", "b.txt"));

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = "*.txt",
            Subdirectories = false,
        });

        // только a.txt в корне; b.txt из подкаталога не найден (не спускаемся)
        var hit = Assert.Single(result.Hits);
        Assert.Equal("a.txt", hit.Entry.Name);
    }

    // ─── Поиск по содержимому ───────────────────────────────────────────

    [Fact]
    public void SearchByContent_FindsFileWithText()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "with.txt"), "first line\nsecret data here\nthird");
        MakeFile(Path.Combine("root", "without.txt"), "nothing relevant");

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mode = SearchMode.ByContent,
            ContentText = "secret data",
        });

        var hit = Assert.Single(result.Hits);
        Assert.Equal("with.txt", hit.Entry.Name);
        Assert.Equal("строка 2", hit.MatchInfo);
    }

    [Fact]
    public void SearchByContent_CaseSensitivity()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"), "SECRET VALUE");

        var insensitive = Service.Search(root, new AdvancedSearchOptions
        {
            Mode = SearchMode.ByContent,
            ContentText = "secret value",
        });
        Assert.Single(insensitive.Hits);

        var sensitive = Service.Search(root, new AdvancedSearchOptions
        {
            Mode = SearchMode.ByContent,
            ContentText = "secret value",
            CaseSensitive = true,
        });
        Assert.Empty(sensitive.Hits);
    }

    [Fact]
    public void SearchByContent_RespectsMaskFilter()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"), "needle");
        MakeFile(Path.Combine("root", "b.log"), "needle");

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mode = SearchMode.ByContent,
            ContentText = "needle",
            Mask = "*.txt",
        });

        var hit = Assert.Single(result.Hits);
        Assert.Equal("a.txt", hit.Entry.Name);
    }

    [Fact]
    public void SearchByContent_ExplicitEncoding_FindsAnsiText()
    {
        var root = MakeDir("root");
        // файл в ANSI (cp1251) — невалидный UTF-8
        var path = Path.Combine(root, "ansi.txt");
        File.WriteAllBytes(path, Encoding.GetEncoding(1251).GetBytes("привет мир"));

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mode = SearchMode.ByContent,
            ContentText = "привет мир",
            Encoding = Encoding.GetEncoding(1251),
        });

        Assert.Single(result.Hits);
    }

    [Fact]
    public void SearchByContent_AutoEncoding_FallsBackToAnsi()
    {
        var root = MakeDir("root");
        var path = Path.Combine(root, "ansi.txt");
        File.WriteAllBytes(path, Encoding.GetEncoding(1251).GetBytes("привет"));

        // без указания кодировки — автоопределение должно найти текст
        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mode = SearchMode.ByContent,
            ContentText = "привет",
        });

        Assert.Single(result.Hits);
    }

    [Fact]
    public void SearchByContent_EmptyText_Throws()
    {
        var root = MakeDir("root");
        Assert.Throws<ArgumentException>(() =>
            Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.ByContent }));
    }

    // ─── Поиск дубликатов ───────────────────────────────────────────────

    [Fact]
    public void FindDuplicates_SameContentDifferentNames_FoundAsGroup()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"), "identical content");
        MakeFile(Path.Combine("root", "b.txt"), "identical content");
        MakeFile(Path.Combine("root", "c.txt"), "different content");

        var result = Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.Duplicates });

        Assert.Equal(2, result.Hits.Count);
        Assert.All(result.Hits, h => Assert.Contains("группа 1", h.MatchInfo));
        Assert.Contains(result.Hits, h => h.Entry.Name == "a.txt");
        Assert.Contains(result.Hits, h => h.Entry.Name == "b.txt");
    }

    [Fact]
    public void FindDuplicates_DifferentContent_NoHits()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"), "content one");
        MakeFile(Path.Combine("root", "b.txt"), "content two");

        var result = Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.Duplicates });

        Assert.Empty(result.Hits);
    }

    [Fact]
    public void FindDuplicates_SameSizeButDifferentContent_NotDuplicates()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"), "AAAA");
        MakeFile(Path.Combine("root", "b.txt"), "BBBB"); // тот же размер, другое содержимое

        var result = Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.Duplicates });

        Assert.Empty(result.Hits);
    }

    [Fact]
    public void FindDuplicates_SamePrefixDifferentTail_NotDuplicates()
    {
        var root = MakeDir("root");
        var prefix = new string('x', 70 * 1024); // больше префикса 64 КБ
        var big = prefix + "TAIL-A";
        var big2 = prefix + "TAIL-B";            // префиксы равны, хвосты различаются
        MakeFile(Path.Combine("root", "a.bin"), big);
        MakeFile(Path.Combine("root", "b.bin"), big2);

        var result = Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.Duplicates });

        Assert.Empty(result.Hits);
    }

    [Fact]
    public void FindDuplicates_TwoGroups_NumberedSeparately()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a1.txt"), "group one content");
        MakeFile(Path.Combine("root", "a2.txt"), "group one content");
        MakeFile(Path.Combine("root", "b1.txt"), "group two content much longer");
        MakeFile(Path.Combine("root", "b2.txt"), "group two content much longer");

        var result = Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.Duplicates });

        Assert.Equal(4, result.Hits.Count);
        Assert.Contains(result.Hits, h => h.MatchInfo!.StartsWith("группа 1"));
        Assert.Contains(result.Hits, h => h.MatchInfo!.StartsWith("группа 2"));
    }

    [Fact]
    public void FindDuplicates_InSubdirectories_Found()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "top.txt"), "same");
        MakeFile(Path.Combine("root", "sub", "nested.txt"), "same");

        var result = Service.Search(root, new AdvancedSearchOptions { Mode = SearchMode.Duplicates });

        Assert.Equal(2, result.Hits.Count);
    }
}