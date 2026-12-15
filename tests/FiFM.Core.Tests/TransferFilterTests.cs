using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class TransferFilterTests
{
    private static FileEntry File(string name) => new() { FullPath = "/d/" + name, Name = name, IsDirectory = false };
    private static FileEntry Dir(string name) => new() { FullPath = "/d/" + name, Name = name, IsDirectory = true };

    [Fact]
    public void None_AcceptsEverything()
    {
        Assert.False(TransferFilter.None.HasMasks);
        Assert.True(TransferFilter.None.Accept("anything.txt"));
    }

    [Fact]
    public void IncludeMask_KeepsMatching()
    {
        var filter = new TransferFilter(IncludeMask: "*.txt");
        Assert.True(filter.Accept("report.txt"));
        Assert.False(filter.Accept("image.png"));
    }

    [Fact]
    public void ExcludeMask_DropsMatching()
    {
        var filter = new TransferFilter(ExcludeMask: "*.tmp");
        Assert.True(filter.Accept("report.txt"));
        Assert.False(filter.Accept("cache.tmp"));
    }

    [Fact]
    public void IncludeAndExclude_BothApply()
    {
        var filter = new TransferFilter("*.txt", "*.log");
        Assert.True(filter.Accept("notes.txt"));
        Assert.False(filter.Accept("notes.log"));
        Assert.False(filter.Accept("photo.jpg"));
    }

    [Fact]
    public void Filter_ListOfFileEntries()
    {
        var items = new[] { File("a.txt"), File("b.log"), File("c.txt") };
        var filter = new TransferFilter(IncludeMask: "*.txt");

        var result = filter.Filter(items);

        Assert.Equal(2, result.Count);
        Assert.All(result, e => Assert.EndsWith(".txt", e.Name));
    }

    [Fact]
    public void Filter_NoMasks_ReturnsSameList()
    {
        var items = new[] { File("a.txt"), File("b.log") };
        Assert.Same(items, TransferFilter.None.Filter(items));
    }

    [Fact]
    public void FilterNames_Works()
    {
        var names = new[] { "one.txt", "two.md", "three.txt" };
        var filter = new TransferFilter(ExcludeMask: "*.md");

        var result = filter.FilterNames(names);

        Assert.Equal(["one.txt", "three.txt"], result);
    }

    [Fact]
    public void Accept_QuestionMarkMask()
    {
        var filter = new TransferFilter(IncludeMask: "?.txt");
        Assert.True(filter.Accept("a.txt"));
        Assert.False(filter.Accept("ab.txt"));
    }

    [Fact]
    public void Copy_WithExcludeMask_SkipsMatching()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/keep.txt", "keep");
        fs.WriteAllText("/src/skip.tmp", "temp");
        var ops = new FileOperations(fs);

        var items = fs.ListDirectory("/src", new DirectoryListOptions(true));
        var result = ops.Copy(items, "/dst", overwrite: false, filter: new TransferFilter(ExcludeMask: "*.tmp"));

        Assert.True(result.Succeeded);
        Assert.True(fs.Exists("/dst/keep.txt"));
        Assert.False(fs.Exists("/dst/skip.tmp"));
    }

    [Fact]
    public void Copy_WithIncludeMask_KeepsMatching()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/a.txt", "a");
        fs.WriteAllText("/src/b.md", "b");
        var ops = new FileOperations(fs);

        var items = fs.ListDirectory("/src", new DirectoryListOptions(true));
        ops.Copy(items, "/dst", overwrite: false, filter: new TransferFilter(IncludeMask: "*.txt"));

        Assert.True(fs.Exists("/dst/a.txt"));
        Assert.False(fs.Exists("/dst/b.md"));
    }

    [Fact]
    public void Move_WithExcludeMask_SkipsMatching()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/keep.txt", "keep");
        fs.WriteAllText("/src/skip.tmp", "temp");
        var ops = new FileOperations(fs);

        var items = fs.ListDirectory("/src", new DirectoryListOptions(true));
        ops.Move(items, "/dst", overwrite: false, filter: new TransferFilter(ExcludeMask: "*.tmp"));

        Assert.True(fs.Exists("/dst/keep.txt"));
        Assert.True(fs.Exists("/src/skip.tmp")); // исключённый остался на месте
    }

    [Fact]
    public void TransferCross_WithExcludeMask_SkipsInRecursion()
    {
        var source = new InMemoryFileSystem();
        source.CreateDirectory("/src/sub");
        source.WriteAllText("/src/keep.txt", "keep");
        source.WriteAllText("/src/skip.tmp", "temp");
        source.WriteAllText("/src/sub/keep2.txt", "keep2");
        source.WriteAllText("/src/sub/skip2.tmp", "temp2");

        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/dst");

        var items = source.ListDirectory("/src", new DirectoryListOptions(true));
        var ops = new FileOperations(source);
        var result = ops.TransferCross(items, source, dest, "/dst", overwrite: false, deleteSource: false,
            filter: new TransferFilter(ExcludeMask: "*.tmp"));

        Assert.True(result.Succeeded);
        Assert.True(dest.Exists("/dst/keep.txt"));
        Assert.False(dest.Exists("/dst/skip.tmp"));
        Assert.True(dest.Exists("/dst/sub/keep2.txt"));
        Assert.False(dest.Exists("/dst/sub/skip2.tmp"));
    }

    [Fact]
    public void TransferCross_WithoutFilter_CopiesEverything()
    {
        var source = new InMemoryFileSystem();
        source.CreateDirectory("/src");
        source.WriteAllText("/src/a.txt", "a");
        source.WriteAllText("/src/b.tmp", "b");

        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/dst");

        var ops = new FileOperations(source);
        ops.TransferCross(source.ListDirectory("/src", new DirectoryListOptions(true)),
            source, dest, "/dst", overwrite: false, deleteSource: false);

        Assert.True(dest.Exists("/dst/a.txt"));
        Assert.True(dest.Exists("/dst/b.tmp"));
    }

    [Fact]
    public void Filter_NullItems_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => TransferFilter.None.Filter(null!));
        Assert.Throws<ArgumentNullException>(() => TransferFilter.None.FilterNames(null!));
        Assert.Throws<ArgumentNullException>(() => TransferFilter.None.Accept(null!));
    }
}