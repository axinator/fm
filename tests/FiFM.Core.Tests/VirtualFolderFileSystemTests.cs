using System.Text;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class VirtualFolderFileSystemTests : IDisposable
{
    private readonly InMemoryFileSystem _ftp;
    private readonly InMemoryFileSystem _s3;
    private readonly InMemoryFileSystem _local;
    private readonly VirtualFolderFileSystem _vfs;

    public VirtualFolderFileSystemTests()
    {
        // Подготавливаем три источника
        _ftp = new InMemoryFileSystem();
        _ftp.CreateDirectory("/pub");
        _ftp.CreateDirectory("/pub/docs");
        _ftp.WriteAllText("/pub/readme.txt", "FTP readme");
        _ftp.WriteAllText("/pub/docs/guide.md", "# Guide");

        _s3 = new InMemoryFileSystem();
        _s3.CreateDirectory("/bucket");
        _s3.WriteAllText("/bucket/data.csv", "id,name\n1,test");

        _local = new InMemoryFileSystem();
        _local.CreateDirectory(@"C:\Projects");
        _local.CreateDirectory(@"C:\Projects\src");
        _local.WriteAllText(@"C:\Projects\src\main.cs", "class Program {}");

        // Виртуальная ФС: три монтирования
        _vfs = new VirtualFolderFileSystem([
            new("FTP", _ftp, "/"),
            new("S3", _s3, "/bucket"),
            new("Local", _local, @"C:\Projects"),
        ]);
    }

    public void Dispose()
    {
        // InMemoryFileSystem не требует явного освобождения
    }

    [Fact]
    public void Constructor_DuplicateAlias_Throws()
    {
        var fs1 = new InMemoryFileSystem();
        var fs2 = new InMemoryFileSystem();
        Assert.Throws<ArgumentException>(() => new VirtualFolderFileSystem([
            new("Dup", fs1, "/"),
            new("Dup", fs2, "/"),
        ]));
    }

    [Fact]
    public void Constructor_InvalidAlias_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<ArgumentException>(() => new VirtualFolderFileSystem([
            new("Bad/Alias", fs, "/"),
        ]));
        Assert.Throws<ArgumentException>(() => new VirtualFolderFileSystem([
            new("..", fs, "/"),
        ]));
    }

    [Fact]
    public void GetRoots_ReturnsSlash()
    {
        Assert.Equal(["/"], _vfs.GetRoots());
    }

    [Fact]
    public void ListDirectory_Root_ListsAliases()
    {
        var entries = _vfs.ListDirectory("/", new DirectoryListOptions());
        var names = entries.Select(e => e.Name).ToList();
        Assert.Contains("FTP", names);
        Assert.Contains("S3", names);
        Assert.Contains("Local", names);
        Assert.All(entries, e => Assert.True(e.IsDirectory));
    }

    [Fact]
    public void Exists_Alias_ReturnsTrue()
    {
        Assert.True(_vfs.Exists("/FTP"));
        Assert.True(_vfs.Exists("/S3"));
        Assert.True(_vfs.Exists("/Local"));
        Assert.False(_vfs.Exists("/Unknown"));
    }

    [Fact]
    public void IsDirectory_Alias_ReturnsTrue()
    {
        Assert.True(_vfs.IsDirectory("/FTP"));
        Assert.True(_vfs.IsDirectory("/S3"));
        Assert.True(_vfs.IsDirectory("/Local"));
    }

    [Fact]
    public void ListDirectory_ThroughAlias_ProxiesToSource()
    {
        var entries = _vfs.ListDirectory("/FTP/pub", new DirectoryListOptions());
        var names = entries.Select(e => e.Name).ToList();
        Assert.Contains("readme.txt", names);
        Assert.Contains("docs", names);
    }

    [Fact]
    public void ReadFile_ThroughAlias_ProxiesToSource()
    {
        var text = _vfs.ReadAllText("/FTP/pub/readme.txt");
        Assert.Equal("FTP readme", text);
    }

    [Fact]
    public void ReadFile_NestedAlias_ProxiesCorrectly()
    {
        var text = _vfs.ReadAllText("/S3/data.csv");
        Assert.Equal("id,name\n1,test", text);
    }

    [Fact]
    public void WriteFile_ThroughAlias_ProxiesToSource()
    {
        _vfs.WriteAllText("/FTP/pub/new.txt", "New file");
        Assert.True(_ftp.Exists("/pub/new.txt"));
        Assert.Equal("New file", _ftp.ReadAllText("/pub/new.txt"));
    }

    [Fact]
    public void CreateDirectory_ThroughAlias_ProxiesToSource()
    {
        _vfs.CreateDirectory("/S3/folder");
        Assert.True(_s3.IsDirectory("/bucket/folder"));
    }

    [Fact]
    public void CreateFile_ThroughAlias_ProxiesToSource()
    {
        _vfs.CreateFile("/Local/temp.dat");
        Assert.True(_local.Exists(@"C:\Projects\temp.dat"));
    }

    [Fact]
    public void DeleteFile_ThroughAlias_ProxiesToSource()
    {
        _vfs.DeleteFile("/FTP/pub/readme.txt");
        Assert.False(_ftp.Exists("/pub/readme.txt"));
    }

    [Fact]
    public void Move_WithinSameSource_Works()
    {
        _vfs.Move("/FTP/pub/readme.txt", "/FTP/pub/moved.txt");
        Assert.False(_ftp.Exists("/pub/readme.txt"));
        Assert.True(_ftp.Exists("/pub/moved.txt"));
    }

    [Fact]
    public void Move_BetweenSources_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _vfs.Move("/FTP/pub/readme.txt", "/S3/copied.txt"));
    }

    [Fact]
    public void CopyFile_WithinSameSource_Works()
    {
        _vfs.CopyFile("/FTP/pub/readme.txt", "/FTP/pub/copy.txt", false);
        Assert.True(_ftp.Exists("/pub/copy.txt"));
        Assert.Equal("FTP readme", _ftp.ReadAllText("/pub/copy.txt"));
    }

    [Fact]
    public void CopyFile_BetweenSources_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _vfs.CopyFile("/FTP/pub/readme.txt", "/S3/copy.txt", false));
    }

    [Fact]
    public void GetFreeSpace_ProxiesToSource()
    {
        var space = _vfs.GetFreeSpace("/FTP/pub");
        Assert.True(space > 0);
    }

    [Fact]
    public void GetFileTimes_ProxiesToSource()
    {
        var times = _vfs.GetFileTimes("/FTP/pub/readme.txt");
        Assert.NotEqual(default, times.LastWrite);
    }

    [Fact]
    public void Capabilities_IncludesExpectedFlags()
    {
        var caps = _vfs.Capabilities;
        Assert.True(caps.Has(FsCapabilityKind.PosixPaths));
        Assert.True(caps.Has(FsCapabilityKind.Move));
        Assert.True(caps.Has(FsCapabilityKind.CopyDirectory));
        Assert.True(caps.Has(FsCapabilityKind.Streaming));
    }

    [Fact]
    public void ListDirectory_FilterMask_FiltersAliases()
    {
        var entries = _vfs.ListDirectory("/", new DirectoryListOptions(FilterMask: "F*"));
        var names = entries.Select(e => e.Name).ToList();
        Assert.Contains("FTP", names);
        Assert.DoesNotContain("S3", names);
    }

    [Fact]
    public void OpenRead_ProxiesToSource()
    {
        using var stream = _vfs.OpenRead("/FTP/pub/readme.txt");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var content = reader.ReadToEnd();
        Assert.Equal("FTP readme", content);
    }

    [Fact]
    public void WriteAllBytes_ProxiesToSource()
    {
        var data = Encoding.UTF8.GetBytes("Binary data");
        _vfs.WriteAllBytes("/S3/binary.bin", data);
        Assert.True(_s3.Exists("/bucket/binary.bin"));
        Assert.Equal(data, _s3.ReadAllBytes("/bucket/binary.bin"));
    }
}