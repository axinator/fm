using System.IO.Compression;
using System.Text;
using FiFM.Core;
using FiFM.Core.Archives;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты SRCH-01: поиск в архивах — разбор архивных путей (TrySplit),
/// обход записей архива как каталога, поиск по имени и содержимому
/// внутри ZIP; поиск не зависит от файловой системы (архив читается
/// поставщиком напрямую).
/// </summary>
public class ArchiveSearchTests : TempDirFixture
{
    /// <summary>Создаёт ZIP-архив с записями и возвращает путь.</summary>
    private string CreateZip(string name, params (string Name, string Content)[] entries)
    {
        var path = Path.Combine(Root, name);
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = zip.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(content);
        }
        return path;
    }

    // ─── TrySplit ────────────────────────────────────────────────────────

    /// <summary>Windows-путь: файл архива и внутренний каталог.</summary>
    [Fact]
    public void TrySplit_WindowsPath_SplitsFileAndInner()
    {
        Assert.True(ArchivePath.TrySplit(
            @"zip:C:\data\a.zip/inner/dir", f => f.EndsWith(".zip"),
            out var archiveFile, out var inner));
        Assert.Equal(@"C:\data\a.zip", archiveFile);
        Assert.Equal("inner/dir", inner);
    }

    /// <summary>POSIX-путь: самый длинный архивный префикс — файл архива.</summary>
    [Fact]
    public void TrySplit_PosixPath_SplitsAtLongestArchivePrefix()
    {
        Assert.True(ArchivePath.TrySplit(
            "zip:/home/user/a.zip/inner", f => f.EndsWith(".zip"),
            out var archiveFile, out var inner));
        Assert.Equal("/home/user/a.zip", archiveFile);
        Assert.Equal("inner", inner);
    }

    /// <summary>Путь к архиву без внутреннего каталога: inner пуст.</summary>
    [Fact]
    public void TrySplit_RootOnly_InnerEmpty()
    {
        Assert.True(ArchivePath.TrySplit(
            @"zip:C:\a.zip", f => f.EndsWith(".zip"),
            out var archiveFile, out var inner));
        Assert.Equal(@"C:\a.zip", archiveFile);
        Assert.Equal("", inner);
    }

    /// <summary>Неархивный путь: TrySplit возвращает false.</summary>
    [Fact]
    public void TrySplit_NonArchive_ReturnsFalse()
    {
        Assert.False(ArchivePath.TrySplit(
            @"C:\data\folder", _ => true, out _, out _));
    }

    // ─── Поиск по имени в архиве ────────────────────────────────────────

    /// <summary>Поиск по имени находит вложенные файлы архива (рекурсия).</summary>
    [Fact]
    public void SearchByName_InArchive_FindsNestedFiles()
    {
        var zip = CreateZip("a.zip",
            ("top.txt", "верхний"),
            ("sub/inner.txt", "вложенный"),
            ("sub/deep/deeper.txt", "глубокий"));
        var search = new AdvancedSearchService(new InMemoryFileSystem(), new ArchiveService());

        var result = search.Search(
            ArchivePath.Zip(zip),
            new AdvancedSearchOptions { Mode = SearchMode.ByName, Mask = "*.txt" });

        Assert.Empty(result.Errors);
        Assert.Equal(3, result.Hits.Count);
        Assert.Contains(result.Hits, h => h.Entry.Name == "top.txt");
        Assert.Contains(result.Hits, h => h.Entry.Name == "inner.txt");
        Assert.Contains(result.Hits, h => h.Entry.Name == "deeper.txt");
    }

    /// <summary>Без рекурсии — только записи верхнего уровня архива.</summary>
    [Fact]
    public void SearchByName_InArchive_NoSubdirs_OnlyTopLevel()
    {
        var zip = CreateZip("b.zip",
            ("top.txt", "верхний"),
            ("sub/inner.txt", "вложенный"));
        var search = new AdvancedSearchService(new InMemoryFileSystem(), new ArchiveService());

        var result = search.Search(
            ArchivePath.Zip(zip),
            new AdvancedSearchOptions { Mode = SearchMode.ByName, Mask = "*.txt", Subdirectories = false });

        Assert.Single(result.Hits);
        Assert.Equal("top.txt", result.Hits[0].Entry.Name);
    }

    /// <summary>Поиск по содержимому находит текст внутри архива.</summary>
    [Fact]
    public void SearchByContent_InArchive_FindsText()
    {
        var zip = CreateZip("c.zip",
            ("readme.txt", "обычный текст"),
            ("sub/inner.txt", "секретный маркер здесь"));
        var search = new AdvancedSearchService(new InMemoryFileSystem(), new ArchiveService());

        var result = search.Search(
            ArchivePath.Zip(zip),
            new AdvancedSearchOptions
            {
                Mode = SearchMode.ByContent,
                Mask = "*",
                ContentText = "маркер",
            });

        Assert.Empty(result.Errors);
        var hit = Assert.Single(result.Hits);
        Assert.Equal("inner.txt", hit.Entry.Name);
        Assert.StartsWith("строка ", hit.MatchInfo);
    }

    /// <summary>Поиск по содержимому в корне архива без вложенных каталогов.</summary>
    [Fact]
    public void SearchByContent_InArchive_RootLevel_FindsText()
    {
        var zip = CreateZip("d.zip", ("single.txt", "needle in haystack"));
        var search = new AdvancedSearchService(new InMemoryFileSystem(), new ArchiveService());

        var result = search.Search(
            ArchivePath.Zip(zip),
            new AdvancedSearchOptions
            {
                Mode = SearchMode.ByContent,
                Mask = "*",
                ContentText = "needle",
            });

        var hit = Assert.Single(result.Hits);
        Assert.Equal("single.txt", hit.Entry.Name);
    }

    /// <summary>Повреждённый архив: ошибка попадает в Errors, поиск не падает.</summary>
    [Fact]
    public void Search_CorruptedArchive_ReportsError()
    {
        var bad = Path.Combine(Root, "bad.zip");
        File.WriteAllText(bad, "не архив");
        var search = new AdvancedSearchService(new InMemoryFileSystem(), new ArchiveService());

        var result = search.Search(
            ArchivePath.Zip(bad),
            new AdvancedSearchOptions { Mode = SearchMode.ByName, Mask = "*" });

        Assert.Empty(result.Hits);
        Assert.NotEmpty(result.Errors);
    }
}