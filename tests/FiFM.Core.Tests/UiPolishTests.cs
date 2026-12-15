using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты плотности интерфейса (UI-06) и масштабирования (UI-07).</summary>
public class UiDensityTests
{
    [Fact]
    public void Zoom_Increase_Step() =>
        Assert.Equal(1.1, UiDensity.Zoom(1.0, 1));

    [Fact]
    public void Zoom_Decrease_Step() =>
        Assert.Equal(0.9, UiDensity.Zoom(1.0, -1));

    [Fact]
    public void Zoom_ClampsToMin() =>
        Assert.Equal(UiDensity.MinScale, UiDensity.Zoom(0.1, -10));

    [Fact]
    public void Zoom_ClampsToMax() =>
        Assert.Equal(UiDensity.MaxScale, UiDensity.Zoom(5.0, 10));

    [Fact]
    public void Zoom_NoFloatDrift()
    {
        var scale = 1.0;
        for (var i = 0; i < 5; i++) scale = UiDensity.Zoom(scale, 1);
        Assert.Equal(1.5, scale);
    }
}

/// <summary>Тесты статусной строки панели (UI-08).</summary>
public class StatusBarBuilderTests
{
    private static FileEntry File(string name) => new()
    {
        FullPath = "/d/" + name,
        Name = name,
        IsDirectory = false,
        Size = 100,
        Modified = DateTime.Now,
    };

    [Fact]
    public void Build_PathAndCounts()
    {
        var fs = new InMemoryFileSystem();
        var entries = new List<FileEntry> { File("a.txt"), File("b.txt") };
        var text = StatusBarBuilder.Build(fs, "/d", entries, 0, 0);
        Assert.StartsWith("/d | ", text, StringComparison.Ordinal);
        Assert.Contains("элементов: 2", text, StringComparison.Ordinal);
        Assert.Contains("каталогов: 0", text, StringComparison.Ordinal);
        Assert.Contains("файлов: 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_Selection_Shown()
    {
        var fs = new InMemoryFileSystem();
        var text = StatusBarBuilder.Build(fs, "/d", [File("a.txt")], 1, 100);
        Assert.Contains("выделено: 1", text, StringComparison.Ordinal);
        Assert.Contains("100", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Build_NullArgs_Throw()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<ArgumentNullException>(() => StatusBarBuilder.Build(null!, "/d", [], 0, 0));
        Assert.Throws<ArgumentNullException>(() => StatusBarBuilder.Build(fs, "/d", null!, 0, 0));
    }

    [Fact]
    public void Build_FreeSpace_ShownWhenSupported()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        var text = StatusBarBuilder.Build(fs, "/d", [], 0, 0);
        // У InMemoryFileSystem FreeSpace поддерживается — часть «свободно» присутствует.
        Assert.Contains("свободно", text, StringComparison.Ordinal);
    }
}
