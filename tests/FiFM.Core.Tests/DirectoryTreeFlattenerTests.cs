using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты плоского представления дерева каталогов (PNL-13 / PERF-01):
/// вложенные expander-ы заменены на плоский список с отступами.
/// Узлы строятся через InMemoryFileSystem (LoadChildren читает ФС).
/// </summary>
public class DirectoryTreeFlattenerTests
{
    private static readonly InMemoryFileSystem Fs = Create();

    private static InMemoryFileSystem Create()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        fs.SeedFile("/d/a.txt", "1");
        fs.SeedDirectory("/d/b");
        fs.SeedFile("/d/b/c.txt", "2");
        fs.SeedDirectory("/d/b/e");
        fs.SeedDirectory("/d/d");
        return fs;
    }

    private static DirectoryTreeNode Dir(string path) => new(path);

    [Fact]
    public void Flatten_CollapsedRoots_OnlyRoots()
    {
        var a = Dir("/d/a");
        var b = Dir("/d/d");
        var rows = DirectoryTreeFlattener.Flatten([a, b]);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(0, r.Depth));
    }

    [Fact]
    public void Flatten_ExpandedRoot_IncludesChildren()
    {
        var root = Dir("/d");
        var rows = DirectoryTreeFlattener.Flatten([root]);
        Assert.Single(rows);

        root.LoadChildren(Fs);
        root.IsExpanded = true;
        rows = DirectoryTreeFlattener.Flatten([root]);

        Assert.Equal(3, rows.Count); // /d, /d/b, /d/d
        Assert.Equal(0, rows[0].Depth);
        Assert.All(rows.Skip(1), r => Assert.Equal(1, r.Depth));
    }

    [Fact]
    public void Flatten_DeepChain_DepthMatches()
    {
        var top = Dir("/d");
        top.LoadChildren(Fs);
        top.IsExpanded = true;
        var mid = top.Children.Single(c => c.Path.EndsWith("/b"));
        mid.LoadChildren(Fs);
        mid.IsExpanded = true;

        var rows = DirectoryTreeFlattener.Flatten([top]);

        Assert.Equal(4, rows.Count); // /d, /d/b, /d/b/e, /d/d
        Assert.Equal([0, 1, 2, 1], rows.Select(r => r.Depth).ToArray());
        Assert.Equal("/d/b/e", rows[2].Node.Path);
    }

    [Fact]
    public void Toggle_Expanded_ExpandsInPlace()
    {
        var root = Dir("/d");
        var rows = DirectoryTreeFlattener.Flatten([root]);

        DirectoryTreeFlattener.Toggle(rows, root, Fs);

        Assert.True(root.IsExpanded);
        Assert.Equal(3, rows.Count); // /d, /d/b, /d/d
        Assert.Equal(1, rows[1].Depth);
    }

    [Fact]
    public void Toggle_Collapsed_RemovesChildren()
    {
        var root = Dir("/d");
        var rows = new List<DirectoryTreeFlattener.FlatRow> { new(root, 0) };
        DirectoryTreeFlattener.Toggle(rows, root, Fs);
        Assert.Equal(3, rows.Count); // /d, /d/b, /d/d

        DirectoryTreeFlattener.Toggle(rows, root, Fs);

        Assert.False(root.IsExpanded);
        Assert.Single(rows);
    }

    [Fact]
    public void Toggle_MissingNode_NoOp()
    {
        var root = Dir("/d");
        var rows = DirectoryTreeFlattener.Flatten([root]);
        var stranger = Dir("/x");

        DirectoryTreeFlattener.Toggle(rows, stranger, Fs);

        Assert.Single(rows);
    }

    [Fact]
    public void Toggle_DeepInsert_KeepOrder()
    {
        var top = Dir("/d");
        var rows = DirectoryTreeFlattener.Flatten([top]);

        DirectoryTreeFlattener.Toggle(rows, top, Fs);
        Assert.Equal(3, rows.Count); // /d, /d/b, /d/d

        var b = top.Children.Single(c => c.Path.EndsWith("/b"));
        DirectoryTreeFlattener.Toggle(rows, b, Fs);

        Assert.Equal(4, rows.Count);
        Assert.Equal("/d", rows[0].Node.Path);
        Assert.Equal("/d/b", rows[1].Node.Path);
        Assert.Equal("/d/b/e", rows[2].Node.Path);
        Assert.Equal(2, rows[2].Depth);
        Assert.Equal("/d/d", rows[3].Node.Path);
    }

    [Fact]
    public void ChildInsertIndex_AfterParent()
    {
        var root = Dir("/d");
        root.LoadChildren(Fs);
        root.IsExpanded = true;
        var rows = DirectoryTreeFlattener.Flatten([root]);

        Assert.Equal(1, DirectoryTreeFlattener.ChildInsertIndex(rows, root));
        Assert.Equal(-1, DirectoryTreeFlattener.ChildInsertIndex(rows, new DirectoryTreeNode("/нет")));
    }
}
