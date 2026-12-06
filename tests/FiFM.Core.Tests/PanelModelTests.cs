using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты модели панели: навигация, выбор,GoUp, OpenSelection, Refresh,
/// фильтры, скрытые файлы, размер выделения.
/// </summary>
public class PanelModelTests : TempDirFixture
{
    /// <summary>Конструктор загружает указанный каталог.</summary>
    [Fact]
    public void Constructor_LoadsDirectory()
    {
        var dir = MakeDir("p");
        MakeFile("a.txt"); // в Root, не в dir — проверим, что виден только dir
        var panel = new PanelModel(Fs, dir);
        Assert.Equal(dir, panel.CurrentPath);
        Assert.Empty(panel.Entries);
    }

    /// <summary>NavigateTo несуществующего каталога выбрасывает исключение.</summary>
    [Fact]
    public void NavigateTo_Missing_Throws()
    {
        var panel = new PanelModel(Fs, Root);
        Assert.Throws<DirectoryNotFoundException>(() => panel.NavigateTo(Path.Combine(Root, "нет")));
    }

    /// <summary>Навигация обновляет историю и очищает выбор.</summary>
    [Fact]
    public void NavigateTo_UpdatesHistoryAndClearsSelection()
    {
        var sub = MakeDir("sub");
        var panel = new PanelModel(Fs, Root);
        panel.Select(Path.Combine(Root, "sub"));
        panel.NavigateTo(sub);
        Assert.Empty(panel.SelectedPaths);
        Assert.True(panel.History.CanGoBack);
    }

    /// <summary>GoUp поднимается на уровень выше.</summary>
    [Fact]
    public void GoUp_MovesToParent()
    {
        var sub = MakeDir("sub");
        var panel = new PanelModel(Fs, sub);
        panel.GoUp();
        Assert.Equal(Root, panel.CurrentPath);
    }

    /// <summary>GoUp в корне переключается на список корней.</summary>
    [Fact]
    public void GoUp_AtRoot_ShowsRoots()
    {
        var root = Fs.GetRoots()[0];
        var panel = new PanelModel(Fs, root);
        panel.GoUp(); // уже корень — показываем корни
        Assert.All(panel.Entries, e => Assert.True(e.IsDirectory));
    }

    /// <summary>OpenSelection переходит в выбранный каталог.</summary>
    [Fact]
    public void OpenSelection_OpensDirectory()
    {
        var sub = MakeDir("opens");
        var panel = new PanelModel(Fs, Root);
        panel.Select(sub);
        Assert.True(panel.OpenSelection());
        Assert.Equal(sub, panel.CurrentPath);
    }

    /// <summary>OpenSelection на файле ничего не делает.</summary>
    [Fact]
    public void OpenSelection_OnFile_DoesNothing()
    {
        var file = MakeFile("f.txt");
        var panel = new PanelModel(Fs, Root);
        panel.Select(file);
        Assert.False(panel.OpenSelection());
        Assert.Equal(Root, panel.CurrentPath);
    }

    /// <summary>Refresh перечитывает каталог и убирает удалённые из выбора.</summary>
    [Fact]
    public void Refresh_PicksUpChanges_AndCleansSelection()
    {
        var file = MakeFile("r.txt");
        var panel = new PanelModel(Fs, Root);
        panel.Select(file);

        File.Delete(file);
        panel.Refresh();

        Assert.Empty(panel.Entries);
        Assert.Empty(panel.SelectedPaths);
    }

    /// <summary>Changed срабатывает при навигации и обновлении.</summary>
    [Fact]
    public void Changed_EventRaised()
    {
        var panel = new PanelModel(Fs, Root);
        int count = 0;
        panel.Changed += () => count++;
        panel.Refresh();
        panel.GoUp(); // Root -> родитель Root (существует)
        Assert.True(count >= 1);
    }

    /// <summary>SelectAll/ClearSelection/InvertSelection работают над выбором.</summary>
    [Fact]
    public void Selection_Operations()
    {
        MakeFile("s1.txt");
        MakeFile("s2.txt");
        var panel = new PanelModel(Fs, Root);

        panel.SelectAll();
        Assert.Equal(2, panel.SelectedPaths.Count);

        panel.ClearSelection();
        Assert.Empty(panel.SelectedPaths);

        panel.Select(Path.Combine(Root, "s1.txt"));
        panel.InvertSelection();
        Assert.Equal([Path.Combine(Root, "s2.txt")], panel.SelectedPaths);
    }

    /// <summary>GetSelectionSize суммирует размеры файлов и каталогов.</summary>
    [Fact]
    public void GetSelectionSize_Sums()
    {
        MakeFile("sz1.txt", "12345"); // 5 байт
        var dir = MakeDir("szdir");
        File.WriteAllText(Path.Combine(dir, "inner.txt"), "123"); // 3 байта

        var panel = new PanelModel(Fs, Root);
        panel.Refresh(); // перечитать каталог после создания файлов
        panel.SelectAll();
        Assert.Equal(5 + 3, panel.GetSelectionSize());
    }

    /// <summary>Фильтр по маске скрывает неподходящие файлы.</summary>
    [Fact]
    public void FilterMask_AppliesOnRefresh()
    {
        MakeFile("k.txt");
        MakeFile("k.log");
        var panel = new PanelModel(Fs, Root);
        panel.FilterMask = "*.txt";
        panel.Refresh();
        Assert.Single(panel.Entries);
        Assert.Equal("k.txt", panel.Entries[0].Name);
    }

    /// <summary>Поиск: панель показывает и каталоги, и файлы вместе.</summary>
    [Fact]
    public void Entries_IncludeDirsAndFiles()
    {
        MakeDir("mixdir");
        MakeFile("mix.txt");
        var panel = new PanelModel(Fs, Root);
        Assert.Equal(2, panel.Entries.Count);
        Assert.True(panel.Entries[0].IsDirectory); // каталог первым
    }
}
