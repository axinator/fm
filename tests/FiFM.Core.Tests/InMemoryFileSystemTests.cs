using System.IO;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты in-memory файловой системы — «мок-провайдера» для проверки
/// list/copy/delete/rename/read/write через единый интерфейс <see cref="IFileSystem"/>.
/// </summary>
public class InMemoryFileSystemTests
{
    private static readonly DirectoryListOptions All = new(ShowHidden: true);
    private static readonly DirectoryListOptions NoHidden = new(ShowHidden: false);

    [Fact]
    public void GetRoots_ReturnsSlash()
    {
        var fs = new InMemoryFileSystem();
        Assert.Equal(["/"], fs.GetRoots());
    }

    [Fact]
    public void CreateDirectory_And_ListDirectory()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/home/user");

        Assert.True(fs.IsDirectory("/home"));
        Assert.True(fs.IsDirectory("/home/user"));
        Assert.False(fs.Exists("/home/missing"));

        var entries = fs.ListDirectory("/home", All);
        var entry = Assert.Single(entries);
        Assert.Equal("user", entry.Name);
        Assert.True(entry.IsDirectory);
    }

    [Fact]
    public void CreateFile_ExistsAndReads()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/data");
        Assert.True(fs.CreateFile("/data/a.txt"));

        fs.WriteAllText("/data/a.txt", "hello");
        Assert.True(fs.Exists("/data/a.txt"));
        Assert.Equal("hello", fs.ReadAllText("/data/a.txt"));
        Assert.Equal("hello", System.Text.Encoding.UTF8.GetString(fs.ReadAllBytes("/data/a.txt")));
    }

    [Fact]
    public void CreateFile_Duplicate_ReturnsFalse()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/d");
        Assert.True(fs.CreateFile("/d/f"));
        Assert.False(fs.CreateFile("/d/f"));
    }

    [Fact]
    public void ListDirectory_SortsDirectoriesFirst()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/root");
        fs.CreateDirectory("/root/zdir");
        fs.CreateFile("/root/afle");

        var entries = fs.ListDirectory("/root", All);
        Assert.Equal("zdir", entries[0].Name);   // каталог первый
        Assert.Equal("afle", entries[1].Name);   // затем файл
    }

    [Fact]
    public void ListDirectory_FilterMask()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/m");
        fs.CreateFile("/m/one.txt");
        fs.CreateFile("/m/two.log");

        var txt = fs.ListDirectory("/m", new DirectoryListOptions(true, "*.txt"));
        Assert.Equal("one.txt", Assert.Single(txt).Name);
    }

    [Fact]
    public void ListDirectory_HiddenFiles()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/h");
        fs.CreateFile("/h/visible");
        fs.CreateFile("/h/.secret");

        Assert.Equal(2, fs.ListDirectory("/h", All).Count);
        Assert.Equal("visible", Assert.Single(fs.ListDirectory("/h", NoHidden)).Name);
    }

    [Fact]
    public void CopyFile_CopiesContent()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/c");
        fs.WriteAllText("/c/src", "data");
        fs.CopyFile("/c/src", "/c/dst", overwrite: false);

        Assert.Equal("data", fs.ReadAllText("/c/dst"));
        Assert.Equal("data", fs.ReadAllText("/c/src")); // источник не удалён
    }

    [Fact]
    public void CopyFile_NoOverwrite_ThrowsWhenExists()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/c");
        fs.WriteAllText("/c/a", "1");
        fs.WriteAllText("/c/b", "2");
        Assert.Throws<IOException>(() => fs.CopyFile("/c/a", "/c/b", overwrite: false));
    }

    [Fact]
    public void CopyDirectory_Recursive()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src/sub");
        fs.WriteAllText("/src/top", "t");
        fs.WriteAllText("/src/sub/nested", "n");

        fs.CopyDirectory("/src", "/dst", overwrite: false);

        Assert.Equal("t", fs.ReadAllText("/dst/top"));
        Assert.Equal("n", fs.ReadAllText("/dst/sub/nested"));
    }

    [Fact]
    public void Move_RenamesFile()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/mv");
        fs.WriteAllText("/mv/old", "x");
        fs.Move("/mv/old", "/mv/new");

        Assert.False(fs.Exists("/mv/old"));
        Assert.Equal("x", fs.ReadAllText("/mv/new"));
    }

    [Fact]
    public void Move_RenamesDirectoryWithChildren()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/mv/dir");
        fs.WriteAllText("/mv/dir/child", "c");
        fs.Move("/mv/dir", "/mv/moved");

        Assert.False(fs.IsDirectory("/mv/dir"));
        Assert.True(fs.IsDirectory("/mv/moved"));
        Assert.Equal("c", fs.ReadAllText("/mv/moved/child"));
    }

    [Fact]
    public void DeleteFile_RemovesFile()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/del");
        fs.WriteAllText("/del/f", "x");
        fs.DeleteFile("/del/f");

        Assert.False(fs.Exists("/del/f"));
    }

    [Fact]
    public void DeleteDirectory_RemovesRecursively()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/del/sub");
        fs.WriteAllText("/del/sub/f", "x");
        fs.WriteAllText("/del/g", "y");

        fs.DeleteDirectory("/del");

        Assert.False(fs.Exists("/del"));
        Assert.False(fs.Exists("/del/sub"));
        Assert.False(fs.Exists("/del/g"));
    }

    [Fact]
    public void DeleteDirectory_CannotDeleteRoot()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<IOException>(() => fs.DeleteDirectory("/"));
    }

    [Fact]
    public void PathNormalization_HandlesDotsAndSlashes()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/a/b");
        fs.WriteAllText("/a/b/../c.txt", "x");

        // «/a/b/../c.txt» нормализуется в «/a/c.txt»
        Assert.True(fs.Exists("/a/c.txt"));
        Assert.Equal("x", fs.ReadAllText("/a/./c.txt")); // «.» отбрасывается
        Assert.Equal("x", fs.ReadAllText("/a//c.txt")); // пустые сегменты отбрасываются
    }

    [Fact]
    public void PathNormalization_Backslashes()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory(@"\win\path");
        Assert.True(fs.IsDirectory("/win/path"));
    }

    [Fact]
    public void MissingFile_ReadThrows()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<FileNotFoundException>(() => fs.ReadAllText("/nope"));
    }

    [Fact]
    public void ListDirectory_MissingDir_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<DirectoryNotFoundException>(() => fs.ListDirectory("/ghost", All));
    }

    [Fact]
    public void FileOperations_WorkThroughInMemoryFs()
    {
        // Проверка, что высокоуровневые операции работают через интерфейс
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/work");
        fs.CreateDirectory("/dest");
        fs.WriteAllText("/work/a.txt", "AAA");

        var ops = new FileOperations(fs);
        var entries = fs.ListDirectory("/work", All);
        var result = ops.Copy(entries, "/dest", overwrite: false);

        Assert.True(result.Succeeded);
        Assert.Equal("AAA", fs.ReadAllText("/dest/a.txt"));
        Assert.True(fs.Exists("/work/a.txt")); // источник не удалён при копировании
    }

    [Fact]
    public void OpenRead_InMemory_ВозвращаетПотокБезИзмененияСостояния()
    {
        // VFS-01/VFS-03: потоковое чтение без временных файлов.
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/a.txt", "data");

        using var stream = fs.OpenRead("/a.txt");
        using var reader = new StreamReader(stream);
        Assert.Equal("data", reader.ReadToEnd());
        // Изменение потока не должно влиять на хранилище ФС
        Assert.Equal("data", fs.ReadAllText("/a.txt"));
    }

    [Fact]
    public void OpenRead_Missing_ThrowsFileNotFound()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<FileNotFoundException>(() => fs.OpenRead("/ghost.txt"));
    }

    [Fact]
    public void OpenRead_ПоУмолчанию_АдаптерПоверхReadAllBytes()
    {
        // Провайдер без переопределения OpenRead получает корректный адаптер.
        var fs = new StubFsNoOpenRead();
        using var stream = ((IFileSystem)fs).OpenRead("/any");
        var buffer = new byte[3];
        Assert.Equal(3, stream.Read(buffer));
        Assert.Equal([1, 2, 3], buffer);
    }

    /// <summary>Провайдер без своего OpenRead — проверяет дефолтную реализацию интерфейса.</summary>
    private sealed class StubFsNoOpenRead : IFileSystem
    {
        public IReadOnlyList<string> GetRoots() => [];
        public bool Exists(string path) => true;
        public bool IsDirectory(string path) => false;
        public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) => [];
        public void CreateDirectory(string path) { }
        public bool CreateFile(string path) => false;
        public void Move(string source, string dest) { }
        public void CopyFile(string sourceFile, string destFile, bool overwrite) { }
        public void CopyDirectory(string sourceDir, string destDir, bool overwrite) { }
        public void DeleteFile(string path) { }
        public void DeleteDirectory(string path) { }
        public long GetFreeSpace(string path) => 0;
        public string ReadAllText(string path) => "";
        public byte[] ReadAllBytes(string path) => [1, 2, 3];
        public void WriteAllBytes(string path, byte[] data) { }
        public void WriteAllText(string path, string text) { }
    }
}