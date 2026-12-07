using System.IO.Compression;
using System.Text;
using FiFM.Core;
using FiFM.Core.Archives;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты просмотра архивов в панели: навигация по «архивному» пути,
/// содержимое архива, переход «..» из архива, повреждённый архив.
/// </summary>
public class PanelModelArchiveTests : TempDirFixture
{
    /// <summary>Создаёт ZIP-архив с указанными записями.</summary>
    private string MakeZip(string name, params (string Entry, string Content)[] entries)
    {
        var path = Path.Combine(Root, name);
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = zip.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
        return path;
    }

    /// <summary>Панель открывается архивом и показывает его содержимое.</summary>
    [Fact]
    public void NavigateTo_Archive_ListsEntries()
    {
        var zip = MakeZip("a.zip", ("f.txt", "данные"), ("sub/g.txt", "вложено"));
        var panel = new PanelModel(Fs, Root);
        panel.NavigateTo(ArchivePath.Zip(zip));
        Assert.Equal(ArchivePath.Zip(zip), panel.CurrentPath);
        // Запись «..» + верхний уровень: f.txt и sub (каталог-предок вложенной записи)
        Assert.Contains(panel.Entries, e => e.Name == "f.txt" && !e.IsDirectory);
        Assert.Contains(panel.Entries, e => e.Name == "sub" && e.IsDirectory);
        Assert.True(panel.Entries[0].IsParent);
    }

    /// <summary>GoUp из архива — в каталог, содержащий архив.</summary>
    [Fact]
    public void GoUp_FromArchive_ReturnsToContainingDirectory()
    {
        var zip = MakeZip("a.zip", ("f.txt", "x"));
        var panel = new PanelModel(Fs, Root);
        panel.NavigateTo(ArchivePath.Zip(zip));
        panel.GoUp();
        Assert.Equal(Path.GetFullPath(Root), Path.GetFullPath(panel.CurrentPath));
        Assert.DoesNotContain(panel.Entries, e => e.IsParent);
    }

    /// <summary>Повреждённый архив — панель не падает, показывает хотя бы «..».</summary>
    [Fact]
    public void NavigateTo_CorruptedArchive_ShowsParentOnly()
    {
        var bad = Path.Combine(Root, "bad.zip");
        File.WriteAllText(bad, "не архив");
        var panel = new PanelModel(Fs, Root);
        panel.NavigateTo(ArchivePath.Zip(bad));
        Assert.Single(panel.Entries);
        Assert.True(panel.Entries[0].IsParent);
    }

    /// <summary>Панель инициализируется архивом сразу.</summary>
    [Fact]
    public void Constructor_ArchivePath_LoadsArchive()
    {
        var zip = MakeZip("a.zip", ("f.txt", "x"));
        var panel = new PanelModel(Fs, ArchivePath.Zip(zip));
        Assert.Contains(panel.Entries, e => e.Name == "f.txt");
    }

    /// <summary>Выбор внутри архива работает; очистка выбора после перехода.</summary>
    [Fact]
    public void Selection_InsideArchive_Works()
    {
        var zip = MakeZip("a.zip", ("f.txt", "x"), ("g.txt", "y"));
        var panel = new PanelModel(Fs, Root);
        panel.NavigateTo(ArchivePath.Zip(zip));
        var file = panel.Entries.First(e => e.Name == "f.txt");
        panel.Select(file.FullPath);
        Assert.Contains(file.FullPath, panel.SelectedPaths);
        panel.NavigateTo(ArchivePath.Zip(zip));
        Assert.Empty(panel.SelectedPaths);
    }
}