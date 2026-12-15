using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты сервиса информационной панели (PNL-02).</summary>
public sealed class InfoPanelServiceTests
{
    private readonly InMemoryFileSystem _fs = new();

    private static FileEntry File(string path, long size) => new()
    {
        FullPath = path,
        Name = Path.GetFileName(path),
        Size = size,
    };

    private static FileEntry Dir(string path) => new()
    {
        FullPath = path,
        Name = Path.GetFileName(path),
        IsDirectory = true,
    };

    private static FileEntry Parent(string path) => new()
    {
        FullPath = path,
        Name = "..",
        IsDirectory = true,
    };

    // Реальная «родительская» запись — статический синглтон FileEntry.ParentEntry (IsParent по reference).
    private static FileEntry RealParent => FileEntry.ParentEntry;

    [Fact]
    public void BuildSummary_CountsFilesAndDirs_ExcludingParent()
    {
        var entries = new[] { RealParent, Dir("/work/sub"), File("/work/a.txt", 100), File("/work/b.txt", 250) };
        var text = InfoPanelService.BuildSummary(_fs, "/work", entries, []);
        Assert.Contains("каталогов: 1, файлов: 2", text);
        Assert.Contains("/work", text);
    }

    [Fact]
    public void BuildSummary_SumsFileSize()
    {
        var entries = new[] { File("/w/a.txt", 1000), File("/w/b.txt", 2000), Dir("/w/d") };
        var text = InfoPanelService.BuildSummary(_fs, "/w", entries, []);
        // 3000 байт → формат FileEntry.FormatSize
        Assert.Contains(FileEntry.FormatSize(3000), text);
    }

    [Fact]
    public void BuildSummary_Selection_ShownWhenAny()
    {
        var a = File("/w/a.txt", 500);
        var b = Dir("/w/d");
        var text = InfoPanelService.BuildSummary(_fs, "/w", [a, b], [a.FullPath, b.FullPath]);
        Assert.Contains("Выделено: 2", text);
        Assert.Contains("каталогов: 1", text);
        Assert.Contains("500", text);
    }

    [Fact]
    public void BuildSummary_NoSelection_MarksNone()
    {
        var text = InfoPanelService.BuildSummary(_fs, "/w", [File("/w/a.txt", 1)], []);
        Assert.Contains("Выделено: нет", text);
    }

    [Fact]
    public void BuildSummary_SelectionIgnoresParentEntry()
    {
        var text = InfoPanelService.BuildSummary(_fs, "/w", [RealParent], [RealParent.FullPath]);
        Assert.Contains("Выделено: нет", text);
    }

    [Fact]
    public void BuildSummary_FreeSpace_ReportedWhenProviderSupports()
    {
        // InMemoryFileSystem поддерживает GetFreeSpace
        var text = InfoPanelService.BuildSummary(_fs, "/w", [], []);
        Assert.Contains("Свободно на диске:", text);
    }

    [Fact]
    public void BuildSummary_EmptyDirectory_NoCrash()
    {
        var text = InfoPanelService.BuildSummary(_fs, "/w", [], []);
        Assert.Contains("каталогов: 0, файлов: 0", text);
        Assert.Contains(FileEntry.FormatSize(0), text);
    }

    [Fact]
    public void BuildSummary_NullArgs_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => InfoPanelService.BuildSummary(null!, "/w", [], []));
        Assert.Throws<ArgumentNullException>(() => InfoPanelService.BuildSummary(_fs, "/w", null!, []));
        Assert.Throws<ArgumentNullException>(() => InfoPanelService.BuildSummary(_fs, "/w", [], null!));
    }
}