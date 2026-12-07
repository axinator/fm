using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты модели дерева каталогов: корни, ленивая загрузка детей,
/// раскрытие пути (Reveal), недоступные ветки.
/// </summary>
public class DirectoryTreeTests : TempDirFixture
{
    /// <summary>Корни дерева — корни ФС.</summary>
    [Fact]
    public void Roots_FromFileSystem()
    {
        var tree = new DirectoryTreeModel(Fs);
        Assert.NotEmpty(tree.Roots);
        foreach (var root in tree.Roots)
            Assert.Equal(root.Path, Fs.GetRoots().First(r => r == root.Path));
    }

    /// <summary>Дети загружаются лениво: до LoadChildren список пуст.</summary>
    [Fact]
    public void LoadChildren_Lazy()
    {
        var sub = MakeDir("sub");
        MakeDir(Path.Combine(sub, "deep"));
        var tree = new DirectoryTreeModel(Fs);
        var root = tree.Roots.First(r => r.Path.StartsWith(Path.GetPathRoot(sub)!));
        Assert.Empty(root.Children); // ещё не загружены
        root.LoadChildren(Fs);
        Assert.NotEmpty(root.Children);
        // Список детей совпадает с реальным списком каталогов (включая скрытые)
        var actual = Fs.ListDirectory(root.Path, new DirectoryListOptions(ShowHidden: true))
            .Where(e => e.IsDirectory && !e.IsParent)
            .Select(e => Path.GetFullPath(e.FullPath))
            .ToList();
        Assert.Equal(actual.Count, root.Children.Count);
        Assert.All(actual, p => Assert.Contains(root.Children, c => c.Path == p));
    }

    /// <summary>Reveal строит цепочку до целевого каталога; предки раскрыты.</summary>
    [Fact]
    public void Reveal_ExpandsPathToTarget()
    {
        var deep = MakeDir(Path.Combine("a", "b", "c"));
        var tree = new DirectoryTreeModel(Fs);
        var node = tree.Reveal(deep);
        Assert.NotNull(node);
        Assert.Equal(Path.GetFullPath(deep), node!.Path);
        // Родительский каталог «b» раскрыт (путь к «c» виден)
        var parent = DirectoryTreeNode.FindAncestor(tree.Roots, Path.GetFullPath(Path.Combine(deep, "..")));
        Assert.NotNull(parent);
        Assert.True(parent!.IsExpanded);
    }

    /// <summary>Reveal для недоступного пути возвращает последний доступный узел.</summary>
    [Fact]
    public void Reveal_MissingBranch_ReturnsAvailableAncestor()
    {
        var tree = new DirectoryTreeModel(Fs);
        var node = tree.Reveal(Path.Combine(Root, "нет", "такого"));
        // Либо корень, либо доступный предок — не null и не сам путь
        Assert.NotNull(node);
        Assert.NotEqual(Path.Combine(Root, "нет", "такого"), node!.Path);
    }

    /// <summary>Reveal для существующего пути возвращает точный узел.</summary>
    [Fact]
    public void Reveal_ExistingPath_ExactNode()
    {
        var sub = MakeDir("sub");
        var tree = new DirectoryTreeModel(Fs);
        var node = tree.Reveal(sub);
        Assert.NotNull(node);
        Assert.Equal(Path.GetFullPath(sub), node!.Path);
    }

    /// <summary>FindAncestor находит узел по пути в.loaded-дереве.</summary>
    [Fact]
    public void FindAncestor_Works()
    {
        var sub = MakeDir("x");
        var tree = new DirectoryTreeModel(Fs);
        tree.Reveal(sub);
        var root = tree.Roots.First(r => r.Path.StartsWith(Path.GetPathRoot(sub)!));
        root.LoadChildren(Fs);
        var found = DirectoryTreeNode.FindAncestor(tree.Roots, Path.GetFullPath(sub));
        Assert.NotNull(found);
        Assert.Equal(Path.GetFullPath(sub), found!.Path);
    }
}