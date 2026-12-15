using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты анализатора дискового пространства (PNL-06).</summary>
public sealed class DiskUsageAnalyzerTests
{
    private static InMemoryFileSystem Fs(params (string Path, int Size)[] files)
    {
        var fs = new InMemoryFileSystem();
        foreach (var (path, size) in files)
        {
            var dir = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(dir)) fs.CreateDirectory(dir);
            fs.WriteAllBytes(path, new byte[size]);
        }
        return fs;
    }

    [Fact]
    public void Analyze_RootNode_AggregatesAll()
    {
        var fs = Fs(("/w/a.txt", 100), ("/w/суб/b.txt", 200));
        var root = new DiskUsageAnalyzer(fs).Analyze("/w");
        Assert.Equal(300, root.Bytes);
        Assert.Single(root.Children);
        Assert.Equal("суб", root.Children[0].Name);
        Assert.Equal(200, root.Children[0].Bytes);
    }

    [Fact]
    public void Analyze_Children_SortedBySizeDescending()
    {
        var fs = Fs(("/w/мал/b.txt", 10), ("/w/сред/c.txt", 50), ("/w/тяж/a.txt", 100));
        var root = new DiskUsageAnalyzer(fs).Analyze("/w");
        Assert.Equal(["тяж", "сред", "мал"], root.Children.Select(c => c.Name).ToArray());
    }

    [Fact]
    public void Analyze_SecondLevel_LimitedToTop10()
    {
        var files = Enumerable.Range(0, 15).Select(i => ("/w/д" + i + "/файл.txt", 1)).ToArray();
        var fs = Fs(files);
        var root = new DiskUsageAnalyzer(fs).Analyze("/w");
        Assert.All(root.Children, c => Assert.True(c.Children.Count <= DiskUsageAnalyzer.TopChildrenCount));
    }

    [Fact]
    public void Analyze_EmptyDirectory_RootZero()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/w");
        var root = new DiskUsageAnalyzer(fs).Analyze("/w");
        Assert.Equal(0, root.Bytes);
        Assert.Empty(root.Children);
    }

    [Fact]
    public void ShareOf_RatioAmongSiblings()
    {
        var a = new DiskUsageAnalyzer.UsageNode("/a", "a", 300, []);
        var b = new DiskUsageAnalyzer.UsageNode("/b", "b", 100, []);
        Assert.Equal(0.75, a.ShareOf([a, b]), precision: 3);
        Assert.Equal(0.25, b.ShareOf([a, b]), precision: 3);
    }

    [Fact]
    public void ShareOf_NoSiblings_Zero()
    {
        var a = new DiskUsageAnalyzer.UsageNode("/a", "a", 100, []);
        Assert.Equal(0, a.ShareOf([]));
    }

    [Fact]
    public void Analyze_CtorNull_Throws()
        => Assert.Throws<ArgumentNullException>(() => new DiskUsageAnalyzer(null!));

    [Fact]
    public void Analyze_EmptyPath_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<ArgumentException>(() => new DiskUsageAnalyzer(fs).Analyze(""));
    }
}