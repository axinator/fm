using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты дерева различий каталогов (DIFF-03): агрегация плоского результата
/// <see cref="DirectoryComparator"/> в иерархию со счётчиками.
/// Файлы-листья не создают узлов — их счётчики живут в родительском каталоге.
/// </summary>
public class DirectoryDiffTreeTests
{
    /// <summary>Создаёт пару независимых in-memory ФС с каталогами /left и /right.</summary>
    private static (InMemoryFileSystem Left, InMemoryFileSystem Right) MakePair()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        left.SeedDirectory("/left");
        right.SeedDirectory("/right");
        return (left, right);
    }

    private static SyncDiffItem Item(string rel, SyncItemState state)
        => new() { RelativePath = rel, State = state };

    [Fact]
    public void Build_EmptyItems_RootsOnly()
    {
        var result = DirectoryDiffTree.Build([]);

        Assert.Empty(result.Left.Children);
        Assert.Empty(result.Right.Children);
        Assert.Equal(0, result.OnlyLeft);
        Assert.Equal(0, result.OnlyRight);
        Assert.Equal(0, result.Differs);
        Assert.Equal(0, result.Identical);
        Assert.Equal(0, result.NodesWithDifferences);
    }

    [Fact]
    public void Build_OnlyLeftItem_CountsOnLeftRoot()
    {
        var result = DirectoryDiffTree.Build([Item("a.txt", SyncItemState.OnlyLeft)]);

        Assert.Equal(1, result.OnlyLeft);
        Assert.Equal(0, result.OnlyRight);
        Assert.Equal(1, result.Left.OnlyLeft);
        Assert.Equal(0, result.Left.OnlyRight);
        // Файл-лист не создаёт узлов: счётчики в корне левой стороны
        Assert.Empty(result.Left.Children);
    }

    [Fact]
    public void Build_OnlyRightItem_CountsOnRightRoot()
    {
        var result = DirectoryDiffTree.Build([Item("b.txt", SyncItemState.OnlyRight)]);

        Assert.Equal(0, result.OnlyLeft);
        Assert.Equal(1, result.OnlyRight);
        Assert.Equal(1, result.Right.OnlyRight);
        Assert.Empty(result.Left.Children);
    }

    [Fact]
    public void Build_DiffersItem_CountsOnBothRoots()
    {
        var result = DirectoryDiffTree.Build([Item("c.txt", SyncItemState.Differs)]);

        Assert.Equal(1, result.Differs);
        Assert.Equal(1, result.Left.Differs);
        Assert.Equal(1, result.Right.Differs);
    }

    [Fact]
    public void Build_IdenticalItem_CountsOnBothRoots()
    {
        var result = DirectoryDiffTree.Build([Item("d.txt", SyncItemState.Identical)]);

        Assert.Equal(1, result.Identical);
        Assert.Equal(1, result.Left.Identical);
        Assert.Equal(1, result.Right.Identical);
    }

    [Fact]
    public void Build_NestedDirectories_CreatesChildNodes()
    {
        var result = DirectoryDiffTree.Build(
        [
            Item("docs/a.txt", SyncItemState.OnlyLeft),
            Item("docs/b.txt", SyncItemState.OnlyRight),
            Item("docs/sub/c.txt", SyncItemState.Differs),
        ]);

        var docs = result.Left.Children.Single(n => n.Name == "docs");
        // Файлы-листья не создают узлов: счётчики живут в родительском каталоге
        Assert.Equal(1, docs.OnlyLeft);  // a.txt
        Assert.Equal(1, docs.Differs);   // агрегировано с sub/c.txt
        Assert.Single(docs.Children);    // только каталог sub

        // OnlyRight считается только на правой стороне: b.txt виден в правом дереве
        var docsRight = result.Right.Children.Single(n => n.Name == "docs");
        Assert.Equal(1, docsRight.OnlyRight); // b.txt

        var sub = docs.Children.Single(n => n.Name == "sub");
        Assert.True(sub.IsDirectory);
        Assert.Equal(1, sub.Differs);
        Assert.Equal("docs/sub", sub.RelativePath);
    }

    [Fact]
    public void Build_MixedStates_AggregatesCounters()
    {
        var result = DirectoryDiffTree.Build(
        [
            Item("x.txt", SyncItemState.OnlyLeft),
            Item("y.txt", SyncItemState.OnlyRight),
            Item("z.txt", SyncItemState.Differs),
            Item("w.txt", SyncItemState.Identical),
        ]);

        Assert.Equal(1, result.OnlyLeft);
        Assert.Equal(1, result.OnlyRight);
        Assert.Equal(1, result.Differs);
        Assert.Equal(1, result.Identical);
        // Только левый файл — счётчик только слева; Differs/Identical — на обеих.
        Assert.Equal(1, result.Left.OnlyLeft);
        Assert.Equal(0, result.Left.OnlyRight);
        Assert.Equal(1, result.Left.Differs);
        Assert.Equal(0, result.Right.OnlyLeft);
        Assert.Equal(1, result.Right.Differs);
    }

    [Fact]
    public void Build_HasDifferences_FlagsNodesWithDifferences()
    {
        var result = DirectoryDiffTree.Build(
        [
            Item("clean.txt", SyncItemState.Identical),
            Item("dir/dirty.txt", SyncItemState.OnlyLeft),
        ]);

        // Корень левой стороны содержит различие; узел dir — тоже.
        // Файл clean.txt — лист, счётчик в корне; dir/dirty.txt — лист в dir.
        Assert.True(result.Left.HasDifferences);
        Assert.True(result.Left.Children.Single(n => n.Name == "dir").HasDifferences);
        Assert.Equal(2, result.NodesWithDifferences);
    }

    [Fact]
    public void Build_TwoFileSystems_RealCompare_AggregatesTree()
    {
        var (left, right) = MakePair();
        left.SeedFile("/left/only-left.txt", "l");
        right.SeedFile("/right/only-right.txt", "r");
        left.SeedDirectory("/left/sub");
        right.SeedDirectory("/right/sub");
        left.SeedFile("/left/sub/both.txt", "same");
        right.SeedFile("/right/sub/both.txt", "same");

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");
        var result = DirectoryDiffTree.Build(items, "C:\\left", "C:\\right");

        Assert.Equal("C:\\left", result.Left.Name);
        Assert.Equal("C:\\right", result.Right.Name);
        Assert.Equal(1, result.OnlyLeft);
        Assert.Equal(1, result.OnlyRight);
        Assert.Equal(1, result.Identical);
        // Ветвь sub присутствует у обеих сторон; identical-элемент — лист в sub
        Assert.Equal(1, result.Left.Children.Single(n => n.Name == "sub").Identical);
        Assert.Equal(1, result.Right.Children.Single(n => n.Name == "sub").Identical);
    }

    [Fact]
    public void Build_ChildrenSortedByName()
    {
        var result = DirectoryDiffTree.Build(
        [
            Item("z/x.txt", SyncItemState.OnlyLeft),
            Item("a/x.txt", SyncItemState.OnlyLeft),
            Item("m/x.txt", SyncItemState.OnlyLeft),
        ]);

        var names = result.Left.Children.Select(n => n.Name).ToList();
        Assert.Equal(["a", "m", "z"], names);
    }

    [Fact]
    public void Build_BackslashPaths_NormalizedToForwardSlashes()
    {
        var result = DirectoryDiffTree.Build([Item(@"docs\a.txt", SyncItemState.OnlyLeft)]);

        var docs = result.Left.Children.Single(n => n.Name == "docs");
        // Файл a.txt — лист: не создаёт узла, счётчик в docs
        Assert.Equal(1, docs.OnlyLeft);
        Assert.Empty(docs.Children);
    }
}