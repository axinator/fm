using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сводки по выделению (META-04): подсчёт файлов/каталогов,
/// суммарного размера (каталоги рекурсивно), разбивки по расширениям,
/// самого большого файла и скрытых элементов.
/// </summary>
public class SelectionSummaryTests
{
    private static InMemoryFileSystem Seed()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/work");
        fs.SeedDirectory("/work/docs");
        fs.SeedFile("/work/a.txt", "aaaa");        // 4 байта
        fs.SeedFile("/work/b.txt", "bb");          // 2 байта
        fs.SeedFile("/work/docs/c.log", "cccccc"); // 6 байт
        return fs;
    }

    private static IReadOnlyList<FileEntry> Selected(IFileSystem fs, params string[] paths) =>
        [.. paths.Select(p =>
            fs.GetFileInfo(p) ?? throw new InvalidOperationException($"Элемент не найден: {p}"))];

    [Fact]
    public void Calculate_FilesAndDirectories_Counts()
    {
        var fs = Seed();
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/work/a.txt", "/work/docs"));
        // a.txt (файл) + docs (каталог c.log внутри): 2 файла, 1 каталог
        Assert.Equal(2, result.Files);
        Assert.Equal(1, result.Directories);
        Assert.Equal(3, result.TotalEntries);
    }

    [Fact]
    public void Calculate_TotalBytes_RecursesDirectories()
    {
        var fs = Seed();
        // a.txt (4) + docs (c.log 6) = 10
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/work/a.txt", "/work/docs"));
        Assert.Equal(10, result.TotalBytes);
    }

    [Fact]
    public void Calculate_Extensions_GroupedBySizeDescending()
    {
        var fs = Seed();
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/work/a.txt", "/work/b.txt"));
        // .txt: 2 файла, 6 байт
        var stat = Assert.Single(result.Extensions);
        Assert.Equal(".txt", stat.Extension);
        Assert.Equal(2, stat.Count);
        Assert.Equal(6, stat.TotalBytes);
    }

    [Fact]
    public void Calculate_Extensions_MissingExtension_GetPlaceholder()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/README", "x");
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/d/README"));
        var stat = Assert.Single(result.Extensions);
        Assert.Equal("(без расширения)", stat.Extension);
    }

    [Fact]
    public void Calculate_Largest_TracksBiggestFile()
    {
        var fs = Seed();
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/work/a.txt", "/work/b.txt"));
        Assert.NotNull(result.Largest);
        Assert.Equal("/work/a.txt", result.Largest!.FullPath);
        Assert.Equal(4, result.Largest.Size);
    }

    [Fact]
    public void Calculate_Hidden_CountsHiddenEntries()
    {
        var fs = Seed();
        fs.SetAttributes("/work/b.txt", FileAttributes.Hidden);
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/work/a.txt", "/work/b.txt"));
        Assert.Equal(1, result.HiddenCount);
    }

    [Fact]
    public void Calculate_EmptySelection_ZeroResult()
    {
        var fs = Seed();
        var result = SelectionSummary.Calculate(fs, []);
        Assert.Equal(0, result.Files);
        Assert.Equal(0, result.Directories);
        Assert.Equal(0, result.TotalBytes);
        Assert.Null(result.Largest);
        Assert.Empty(result.Extensions);
    }

    [Fact]
    public void Calculate_SingleFile_NoDirectories()
    {
        var fs = Seed();
        var result = SelectionSummary.Calculate(fs, Selected(fs, "/work/a.txt"));
        Assert.Equal(1, result.Files);
        Assert.Equal(0, result.Directories);
        Assert.Equal(4, result.TotalBytes);
    }
}
