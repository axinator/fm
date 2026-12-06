using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты RealFileSystem на реальной временной файловой системе:
/// список каталога, фильтры, создание/удаление, копирование.
/// </summary>
public class RealFileSystemTests : TempDirFixture
{
    /// <summary>GetRoots возвращает непустой список корней.</summary>
    [Fact]
    public void GetRoots_NotEmpty()
    {
        var roots = Fs.GetRoots();
        Assert.NotEmpty(roots);
        Assert.All(roots, r => Assert.False(string.IsNullOrEmpty(r)));
    }

    /// <summary>Exists распознаёт существующий каталог и файл.</summary>
    [Fact]
    public void Exists_DirectoryAndFile()
    {
        var dir = MakeDir("d1");
        var file = MakeFile("f1.txt");
        Assert.True(Fs.Exists(dir));
        Assert.True(Fs.Exists(file));
        Assert.False(Fs.Exists(Path.Combine(Root, "нет")));
    }

    /// <summary>IsDirectory корректно различает файлы и каталоги.</summary>
    [Fact]
    public void IsDirectory_Distinguishes()
    {
        var dir = MakeDir("d2");
        var file = MakeFile("f2.txt");
        Assert.True(Fs.IsDirectory(dir));
        Assert.False(Fs.IsDirectory(file));
    }

    /// <summary>Список каталога содержит созданные файлы и папки, папки первые.</summary>
    [Fact]
    public void ListDirectory_ReturnsEntries_DirsFirst()
    {
        MakeDir("subdir");
        MakeFile("a.txt");
        var entries = Fs.ListDirectory(Root, new DirectoryListOptions());
        Assert.Equal(2, entries.Count);
        Assert.True(entries[0].IsDirectory);
        Assert.Equal("subdir", entries[0].Name);
        Assert.Equal("a.txt", entries[1].Name);
        Assert.False(entries[1].IsDirectory);
    }

    /// <summary>Фильтр по маске *.txt оставляет только txt-файлы.</summary>
    [Fact]
    public void ListDirectory_FilterMask_Works()
    {
        MakeFile("a.txt", "1");
        MakeFile("b.log", "2");
        var entries = Fs.ListDirectory(Root, new DirectoryListOptions(FilterMask: "*.txt"));
        Assert.Single(entries);
        Assert.Equal("a.txt", entries[0].Name);
    }

    /// <summary>Фильтр по точной маске с ? работает.</summary>
    [Fact]
    public void ListDirectory_QuestionMask_Works()
    {
        MakeFile("a1.txt");
        MakeFile("ab1.txt"); // не должно подойти: два символа перед .txt
        var entries = Fs.ListDirectory(Root, new DirectoryListOptions(FilterMask: "a?.txt"));
        Assert.Single(entries);
        Assert.Equal("a1.txt", entries[0].Name);
    }

    /// <summary>Скрытые файлы (точка в начале) скрываются при ShowHidden=false на Unix.</summary>
    [Fact]
    public void ListDirectory_HiddenFiles_RespectsOption()
    {
        if (OperatingSystem.IsWindows()) return; // на Windows скрытость — по атрибуту
        File.WriteAllText(Path.Combine(Root, ".hidden"), "x");
        MakeFile("visible.txt");

        var withHidden = Fs.ListDirectory(Root, new DirectoryListOptions(ShowHidden: true));
        var without = Fs.ListDirectory(Root, new DirectoryListOptions(ShowHidden: false));

        Assert.Equal(2, withHidden.Count);
        Assert.Single(without);
        Assert.Equal("visible.txt", without[0].Name);
    }

    /// <summary>Сортировка в списке: каталоги первыми, затем по имени.</summary>
    [Fact]
    public void ListDirectory_SortedByName_DirsFirst()
    {
        MakeDir("zdir");
        MakeFile("b.txt");
        MakeFile("a.txt");
        var entries = Fs.ListDirectory(Root, new DirectoryListOptions());
        Assert.Equal(["zdir", "a.txt", "b.txt"], entries.Select(e => e.Name));
    }

    /// <summary>CreateDirectory создаёт каталог, вложенные — тоже.</summary>
    [Fact]
    public void CreateDirectory_CreatesNested()
    {
        Fs.CreateDirectory(Path.Combine(Root, "a", "b", "c"));
        Assert.True(Directory.Exists(Path.Combine(Root, "a", "b", "c")));
    }

    /// <summary>CreateFile создаёт пустой файл и не перезаписывает существующий.</summary>
    [Fact]
    public void CreateFile_CreatesOnce()
    {
        Assert.True(Fs.CreateFile(Path.Combine(Root, "new.txt")));
        Assert.False(Fs.CreateFile(Path.Combine(Root, "new.txt")));
        Assert.Equal(0, new FileInfo(Path.Combine(Root, "new.txt")).Length);
    }

    /// <summary>CopyFile копирует содержимое; overwrite управляет перезаписью.</summary>
    [Fact]
    public void CopyFile_CopiesContent()
    {
        var src = MakeFile("src.txt", "hello");
        var dst = Path.Combine(Root, "dst.txt");
        Fs.CopyFile(src, dst, overwrite: false);
        Assert.Equal("hello", File.ReadAllText(dst));
        // Без overwrite повторное копирование падает
        Assert.Throws<IOException>(() => Fs.CopyFile(src, dst, overwrite: false));
        // С overwrite — успешное перезаписывание
        File.WriteAllText(dst, "old");
        Fs.CopyFile(src, dst, overwrite: true);
        Assert.Equal("hello", File.ReadAllText(dst));
    }

    /// <summary>CopyDirectory копирует дерево рекурсивно.</summary>
    [Fact]
    public void CopyDirectory_Recursive()
    {
        var src = Path.Combine(Root, "src");
        Directory.CreateDirectory(Path.Combine(src, "inner"));
        File.WriteAllText(Path.Combine(src, "f.txt"), "1");
        File.WriteAllText(Path.Combine(src, "inner", "g.txt"), "2");

        var dst = Path.Combine(Root, "dst");
        Fs.CopyDirectory(src, dst, overwrite: false);

        Assert.Equal("1", File.ReadAllText(Path.Combine(dst, "f.txt")));
        Assert.Equal("2", File.ReadAllText(Path.Combine(dst, "inner", "g.txt")));
    }

    /// <summary>DeleteDirectory удаляет каталог со всем содержимым.</summary>
    [Fact]
    public void DeleteDirectory_Recursive()
    {
        var dir = MakeDir("todel");
        File.WriteAllText(Path.Combine(dir, "a.txt"), "1");
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        Fs.DeleteDirectory(dir);
        Assert.False(Directory.Exists(dir));
    }

    /// <summary>DeleteDirectory удаляет файлы с атрибутом «только чтение».</summary>
    [Fact]
    public void DeleteDirectory_RemovesReadOnlyFiles()
    {
        var dir = MakeDir("ro");
        var file = MakeFile(Path.Combine("ro", "f.txt"));
        File.SetAttributes(file, FileAttributes.ReadOnly);
        Fs.DeleteDirectory(dir);
        Assert.False(Directory.Exists(dir));
    }

    /// <summary>DeleteFile удаляет файл.</summary>
    [Fact]
    public void DeleteFile_Works()
    {
        var file = MakeFile("del.txt");
        Fs.DeleteFile(file);
        Assert.False(File.Exists(file));
    }

    /// <summary>GetFreeSpace возвращает положительное значение.</summary>
    [Fact]
    public void GetFreeSpace_Positive()
    {
        Assert.True(Fs.GetFreeSpace(Root) > 0);
    }

    /// <summary>ReadAllText читает содержимое файла.</summary>
    [Fact]
    public void ReadAllText_Works()
    {
        var file = MakeFile("read.txt", "текст");
        Assert.Equal("текст", Fs.ReadAllText(file));
    }

    /// <summary>Размер в ListDirectory соответствует реальному размеру файла.</summary>
    [Fact]
    public void ListDirectory_SizeMatches()
    {
        var content = new string('a', 123);
        MakeFile("size.txt", content);
        var entry = Fs.ListDirectory(Root, new DirectoryListOptions())
            .First(e => e.Name == "size.txt");
        Assert.Equal(content.Length, entry.Size);
    }
}
