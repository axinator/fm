using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты сервиса размеров папок (PNL-05).</summary>
public sealed class DirectorySizeServiceTests
{
    [Fact]
    public void Measure_EmptyDirectory_Zero()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/w");
        var r = new DirectorySizeService(fs).Measure("/w");
        Assert.Equal(0, r.TotalBytes);
        Assert.Equal(0, r.FileCount);
        Assert.Equal("0 Б", r.SizeText);
    }

    [Fact]
    public void Measure_FlatDirectory_SumsFiles()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/w");
        fs.WriteAllBytes("/w/a.txt", new byte[100]);
        fs.WriteAllBytes("/w/b.txt", new byte[250]);
        var r = new DirectorySizeService(fs).Measure("/w");
        Assert.Equal(350, r.TotalBytes);
        Assert.Equal(2, r.FileCount);
        Assert.Equal(0, r.DirectoryCount);
    }

    [Fact]
    public void Measure_Nested_DirCountAndRecursion()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/w/sub/deep");
        fs.WriteAllBytes("/w/a.txt", new byte[10]);
        fs.WriteAllBytes("/w/sub/b.txt", new byte[20]);
        fs.WriteAllBytes("/w/sub/deep/c.txt", new byte[30]);
        var r = new DirectorySizeService(fs).Measure("/w");
        Assert.Equal(60, r.TotalBytes);
        Assert.Equal(3, r.FileCount);
        Assert.Equal(2, r.DirectoryCount);
    }

    [Fact]
    public void Measure_HiddenFiles_Included()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/w");
        fs.WriteAllBytes("/w/.secret", new byte[7]);
        var r = new DirectorySizeService(fs).Measure("/w");
        Assert.Equal(7, r.TotalBytes);
    }

    [Fact]
    public void Measure_RespectsMaxDepth()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/w/д1/д2");
        fs.WriteAllBytes("/w/д1/д2/глубокий.txt", new byte[5]);
        var r = new DirectorySizeService(fs).Measure("/w", maxDepth: 1);
        Assert.Equal(0, r.TotalBytes); // д2 не обходим на глубине 1
    }

    [Fact]
    public void Measure_MissingDirectory_CountsAsError()
    {
        var fs = new InMemoryFileSystem();
        var r = new DirectorySizeService(fs).Measure("/нет");
        Assert.Equal(1, r.ErrorCount);
        Assert.Equal(0, r.TotalBytes);
    }

    [Fact]
    public void Measure_CtorNull_Throws()
        => Assert.Throws<ArgumentNullException>(() => new DirectorySizeService(null!));

    [Fact]
    public void Measure_EmptyPath_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<ArgumentException>(() => new DirectorySizeService(fs).Measure("  "));
    }
}