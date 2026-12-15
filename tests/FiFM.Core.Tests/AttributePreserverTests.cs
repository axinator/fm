using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class AttributePreserverTests
{
    [Fact]
    public void Preserve_CopiesAttributes()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/a.txt", "data");
        fs.SetAttributes("/a.txt", FileAttributes.ReadOnly | FileAttributes.Hidden);

        var dest = new InMemoryFileSystem();
        dest.WriteAllText("/a.txt", "data");

        var preserver = new AttributePreserver();
        var count = preserver.Preserve(fs, dest, "/a.txt", "/a.txt");

        Assert.Equal(2, count); // атрибуты + права Unix (InMemory поддерживает обе)
        var attrs = AttributeService.Get(dest, "/a.txt");
        Assert.True((attrs & FileAttributes.ReadOnly) != 0);
        Assert.True((attrs & FileAttributes.Hidden) != 0);
    }

    [Fact]
    public void Preserve_CopiesUnixPermissions()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/a.txt", "data");
        fs.SetUnixMode("/a.txt", 0b111_100_100); // 0744

        var dest = new InMemoryFileSystem();
        dest.WriteAllText("/a.txt", "data");

        var preserver = new AttributePreserver();
        preserver.Preserve(fs, dest, "/a.txt", "/a.txt");

        Assert.Equal(fs.GetUnixMode("/a.txt"), dest.GetUnixMode("/a.txt"));
    }

    [Fact]
    public void Preserve_UnsupportedAttributes_StillWorks()
    {
        // RealFileSystem на временном пути поддерживает атрибуты только на Windows;
        // используем InMemory как источник и ФС без атрибутов как приёмник.
        var source = new InMemoryFileSystem();
        source.WriteAllText("/a.txt", "data");

        var destNoAttrs = new NoAttributeFileSystem();
        destNoAttrs.WriteAllText("/a.txt", "data");

        var preserver = new AttributePreserver();
        var count = preserver.Preserve(source, destNoAttrs, "/a.txt", "/a.txt");

        // Приёмник без атрибутов и без прав Unix: ничего не перенесено, но и исключений нет
        Assert.Equal(0, count);
    }

    [Fact]
    public void PreserveDirectory_Recursive()
    {
        var source = new InMemoryFileSystem();
        source.CreateDirectory("/src/sub");
        source.WriteAllText("/src/a.txt", "a");
        source.WriteAllText("/src/sub/b.txt", "b");
        source.SetAttributes("/src/a.txt", FileAttributes.Hidden);
        source.SetAttributes("/src/sub", FileAttributes.System);

        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/dst");
        dest.CreateDirectory("/dst/sub");
        dest.WriteAllText("/dst/a.txt", "a");
        dest.WriteAllText("/dst/sub/b.txt", "b");

        var preserver = new AttributePreserver();
        preserver.PreserveDirectory(source, dest, "/src", "/dst");

        Assert.True((AttributeService.Get(dest, "/dst/a.txt") & FileAttributes.Hidden) != 0);
        Assert.True((AttributeService.Get(dest, "/dst/sub") & FileAttributes.System) != 0);
    }

    [Fact]
    public void TransferCross_PreservesAttributes_WhenPreserverSet()
    {
        var source = new InMemoryFileSystem();
        source.CreateDirectory("/src");
        source.WriteAllText("/src/a.txt", "data");
        source.SetAttributes("/src/a.txt", FileAttributes.Hidden);

        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/dst");

        var ops = new FileOperations(source) { AttributePreserver = new AttributePreserver() };
        var items = source.ListDirectory("/src", new DirectoryListOptions(true));
        var result = ops.TransferCross(items, source, dest, "/dst", overwrite: false, deleteSource: false);

        Assert.True(result.Succeeded);
        Assert.True((AttributeService.Get(dest, "/dst/a.txt") & FileAttributes.Hidden) != 0);
    }

    [Fact]
    public void TransferCross_WithoutPreserver_DoesNotPreserve()
    {
        var source = new InMemoryFileSystem();
        source.CreateDirectory("/src");
        source.WriteAllText("/src/a.txt", "data");
        source.SetAttributes("/src/a.txt", FileAttributes.Hidden);

        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/dst");

        var ops = new FileOperations(source); // без preserver
        var items = source.ListDirectory("/src", new DirectoryListOptions(true));
        ops.TransferCross(items, source, dest, "/dst", overwrite: false, deleteSource: false);

        var attrs = AttributeService.Get(dest, "/dst/a.txt");
        Assert.False((attrs & FileAttributes.Hidden) != 0);
    }

    [Fact]
    public void Preserve_NullArgs_Throws()
    {
        var preserver = new AttributePreserver();
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/a.txt", "x");
        Assert.Throws<ArgumentNullException>(() => preserver.Preserve(null!, fs, "/a.txt", "/a.txt"));
        Assert.Throws<ArgumentNullException>(() => preserver.Preserve(fs, null!, "/a.txt", "/a.txt"));
    }

    /// <summary>ФС, не поддерживающая атрибуты и права Unix.</summary>
    private sealed class NoAttributeFileSystem : IFileSystem
    {
        private readonly InMemoryFileSystem _inner = new();
        public bool SupportsPosixPaths => true;
        public bool SupportsUnixPermissions => false; // права не переносим
        public FsCapabilities Capabilities => new(FsCapabilityKind.None); // ни атрибутов, ни прав
        public IReadOnlyList<string> GetRoots() => _inner.GetRoots();
        public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) => _inner.ListDirectory(path, options);
        public void CreateDirectory(string path) => _inner.CreateDirectory(path);
        public bool CreateFile(string path) => _inner.CreateFile(path);
        public void Move(string sourcePath, string destPath) => _inner.Move(sourcePath, destPath);
        public void Move(string sourcePath, string destPath, bool overwrite) => _inner.Move(sourcePath, destPath, overwrite);
        public void CopyFile(string sourcePath, string destPath, bool overwrite) => _inner.CopyFile(sourcePath, destPath, overwrite);
        public void CopyDirectory(string sourcePath, string destPath, bool overwrite) => _inner.CopyDirectory(sourcePath, destPath, overwrite);
        public void DeleteFile(string path) => _inner.DeleteFile(path);
        public void DeleteDirectory(string path) => _inner.DeleteDirectory(path);
        public long GetFreeSpace(string path) => _inner.GetFreeSpace(path);
        public bool Exists(string path) => _inner.Exists(path);
        public bool IsDirectory(string path) => _inner.IsDirectory(path);
        public string ReadAllText(string path) => _inner.ReadAllText(path);
        public byte[] ReadAllBytes(string path) => _inner.ReadAllBytes(path);
        public Stream OpenRead(string path) => _inner.OpenRead(path);
        public void WriteAllBytes(string path, byte[] data) => _inner.WriteAllBytes(path, data);
        public void WriteAllText(string path, string content) => _inner.WriteAllText(path, content);
        public FileTimes GetFileTimes(string path) => _inner.GetFileTimes(path);
        public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) => _inner.SetFileTimes(path, created, lastAccess, lastWrite);
        public FileAttributes GetAttributes(string path) => _inner.GetAttributes(path);
        public void SetAttributes(string path, FileAttributes attributes) => _inner.SetAttributes(path, attributes);
    }
}