using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты расширенного выделения (PNL-10): диапазон ApplyRange,
/// переключение Toggle, поиск якоря AnchorIndex, зажим ClampIndex.
/// </summary>
public class ExtendedSelectionTests
{
    /// <summary>Диапазон заменяет предыдущее выделение и включает границы.</summary>
    [Fact]
    public void ApplyRange_ReplacesSelection_IncludingBoundaries()
    {
        var paths = new List<string> { "/a", "/b", "/c", "/d" };
        var selected = new HashSet<string> { "/a", "/d" };
        ExtendedSelection.ApplyRange(selected, paths, 1, 2);
        Assert.Equal(new HashSet<string> { "/b", "/c" }, selected);
    }

    /// <summary>Порядок границ не важен: from > to даёт тот же диапазон.</summary>
    [Fact]
    public void ApplyRange_ReversedBoundaries_SameResult()
    {
        var paths = new List<string> { "/a", "/b", "/c" };
        var direct = new HashSet<string>();
        var reversed = new HashSet<string>();
        ExtendedSelection.ApplyRange(direct, paths, 0, 2);
        ExtendedSelection.ApplyRange(reversed, paths, 2, 0);
        Assert.Equal(direct, reversed);
        Assert.Equal(3, reversed.Count);
    }

    /// <summary>Индексы зажимаются в границы списка.</summary>
    [Fact]
    public void ApplyRange_ClampsOutOfBounds()
    {
        var paths = new List<string> { "/a", "/b" };
        var selected = new HashSet<string>();
        ExtendedSelection.ApplyRange(selected, paths, -5, 100);
        Assert.Equal(new HashSet<string> { "/a", "/b" }, selected);
    }

    /// <summary>Пустой список: выделение очищается, исключений нет.</summary>
    [Fact]
    public void ApplyRange_EmptyPaths_ClearsSelection()
    {
        var selected = new HashSet<string> { "/x" };
        ExtendedSelection.ApplyRange(selected, [], 0, 3);
        Assert.Empty(selected);
    }

    /// <summary>Toggle добавляет новый элемент и снимает существующий.</summary>
    [Fact]
    public void Toggle_AddsThenRemoves()
    {
        var selected = new HashSet<string> { "/a" };
        ExtendedSelection.Toggle(selected, "/b");
        Assert.Contains("/b", selected);
        ExtendedSelection.Toggle(selected, "/a");
        Assert.DoesNotContain("/a", selected);
        Assert.Equal(new HashSet<string> { "/b" }, selected);
    }

    /// <summary>AnchorIndex находит элемент и возвращает -1 при отсутствии.</summary>
    [Fact]
    public void AnchorIndex_FoundAndNotFound()
    {
        var paths = new List<string> { "/a", "/b", "/c" };
        Assert.Equal(1, ExtendedSelection.AnchorIndex(paths, "/b"));
        Assert.Equal(-1, ExtendedSelection.AnchorIndex(paths, "/zzz"));
        Assert.Equal(-1, ExtendedSelection.AnchorIndex(paths, null));
    }

    /// <summary>ClampIndex зажимает индекс, пустой список даёт 0.</summary>
    [Fact]
    public void ClampIndex_Edges()
    {
        Assert.Equal(0, ExtendedSelection.ClampIndex(-3, 5));
        Assert.Equal(4, ExtendedSelection.ClampIndex(99, 5));
        Assert.Equal(2, ExtendedSelection.ClampIndex(2, 5));
        Assert.Equal(0, ExtendedSelection.ClampIndex(5, 0));
    }

    /// <summary>PanelModel.SelectRange выделяет диапазон элементов панели.</summary>
    [Fact]
    public void PanelModel_SelectRange_SetsEntriesRange()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/panel");
        fs.SeedFile("/panel/a.txt", "a");
        fs.SeedFile("/panel/b.txt", "b");
        fs.SeedFile("/panel/c.txt", "c");
        fs.SeedFile("/panel/d.txt", "d");
        var model = new PanelModel(fs, "/panel");
        model.SelectRange(1, 2);
        var expected = new HashSet<string> { "/panel/b.txt", "/panel/c.txt" };
        Assert.Equal(expected, model.SelectedPaths);
    }
}