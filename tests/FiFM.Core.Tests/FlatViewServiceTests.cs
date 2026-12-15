using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты плоского вида каталога (PNL-03).</summary>
public sealed class FlatViewServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly IFileSystem _fs;

    public FlatViewServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "fifm-flat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _fs = new RealFileSystem();
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* тест чистит сам */ }
    }

    [Fact]
    public void Build_FlatDirectory_ReturnsEntriesWithDepthZero()
    {
        File.WriteAllText(Path.Combine(_dir, "a.txt"), "");
        var rows = new FlatViewService(_fs).Build(_dir);
        Assert.Contains(rows, r => r.Entry.Name == "a.txt" && r.Depth == 0);
        Assert.DoesNotContain(rows, r => r.Entry.IsParent);
    }

    [Fact]
    public void Build_Subdirectories_AreExpandedWithDepth()
    {
        var sub = Path.Combine(_dir, "под");
        Directory.CreateDirectory(sub);
        File.WriteAllText(Path.Combine(sub, "внутри.txt"), "");
        var rows = new FlatViewService(_fs).Build(_dir);
        var inner = Assert.Single(rows, r => r.Entry.Name == "внутри.txt");
        Assert.Equal(1, inner.Depth);
    }

    [Fact]
    public void Build_RespectsMaxDepth()
    {
        var deep = _dir;
        for (var i = 0; i < 4; i++) { deep = Path.Combine(deep, $"д{i}"); Directory.CreateDirectory(deep); }
        File.WriteAllText(Path.Combine(deep, "глубокий.txt"), "");
        var rows = new FlatViewService(_fs).Build(_dir, maxDepth: 2);
        Assert.DoesNotContain(rows, r => r.Entry.Name == "глубокий.txt");
        // сам каталог д2 на глубине 2 виден
        Assert.Contains(rows, r => r.Entry.Name == "д2" && r.Depth == 2);
    }

    [Fact]
    public void Build_HiddenFiles_OnlyWhenRequested()
    {
        var hiddenPath = Path.Combine(_dir, "скрытый.dat");
        File.WriteAllText(hiddenPath, "");
        File.SetAttributes(hiddenPath, FileAttributes.Hidden);
        try
        {
            var withoutHidden = new FlatViewService(_fs).Build(_dir);
            Assert.DoesNotContain(withoutHidden, r => r.Entry.Name == "скрытый.dat");
            var withHidden = new FlatViewService(_fs).Build(_dir, showHidden: true);
            Assert.Contains(withHidden, r => r.Entry.Name == "скрытый.dat");
        }
        finally
        {
            File.SetAttributes(hiddenPath, FileAttributes.Normal);
        }
    }

    [Fact]
    public void Build_NonexistentDirectory_ReturnsEmpty()
    {
        var rows = new FlatViewService(_fs).Build(Path.Combine(_dir, "нет"));
        Assert.Empty(rows);
    }

    [Fact]
    public void Build_CtorNull_Throws()
        => Assert.Throws<ArgumentNullException>(() => new FlatViewService(null!));
}