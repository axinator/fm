using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты декоратора кэша метаданных <see cref="CachingFileSystem"/> (VFS-05).
/// Проверяют:命中 кэша снимков и списков, истечение TTL, инвалидацию
/// мутирующими операциями по цепочке предков, отсутствие кэша у чтения данных.
/// </summary>
public class CachingFileSystemTests
{
    private static CachingFileSystem NewCached(InMemoryFileSystem? mem = null, int ttlMs = 5000)
        => new(mem ?? new InMemoryFileSystem(), ttlMs);

    [Fact]
    public void GetFileInfo_ПовторныйВызов_ИзКэша()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/readme.txt", "hello");
        var fs = NewCached(mem);

        var first = fs.GetFileInfo("/readme.txt");
        var second = fs.GetFileInfo("/readme.txt");

        Assert.NotNull(first);
        Assert.Same(first, second); // тот же снимок из кэша
        Assert.Equal(1, fs.CacheMisses);
        Assert.Equal(1, fs.CacheHits);
    }

    [Fact]
    public void Exists_IsDirectory_Кэшируются()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedDirectory("/dir");
        var fs = NewCached(mem);

        Assert.True(fs.Exists("/dir"));
        Assert.True(fs.Exists("/dir")); // hit
        Assert.True(fs.IsDirectory("/dir"));
        Assert.True(fs.IsDirectory("/dir")); // hit

        Assert.Equal(2, fs.CacheMisses);
        Assert.Equal(2, fs.CacheHits);
    }

    [Fact]
    public void ListDirectory_РазныеОпции_РазныеЗаписиКэша()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedDirectory("/docs");
        var fs = NewCached(mem);

        var all = fs.ListDirectory("/docs", new DirectoryListOptions());
        var sameAgain = fs.ListDirectory("/docs", new DirectoryListOptions());
        var filtered = fs.ListDirectory("/docs", new DirectoryListOptions(FilterMask: "*.txt"));

        Assert.Same(all, sameAgain);              // hit по тому же ключу
        Assert.NotSame(all, filtered);            // другой ключ — другой вызов
        Assert.Equal(2, fs.CacheMisses);
        Assert.Equal(1, fs.CacheHits);
    }

    [Fact]
    public void Ttl_Истечение_СледующийВызов_Промах()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/f.txt", "x");
        var fs = NewCached(mem, ttlMs: 1);

        fs.GetFileInfo("/f.txt");
        Thread.Sleep(30); // TTL гарантированно истёк
        fs.GetFileInfo("/f.txt");

        Assert.Equal(2, fs.CacheMisses);
        Assert.Equal(0, fs.CacheHits);
    }

    [Fact]
    public void DeleteFile_ИнвалидируетСписокРодителя()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/a.txt", "1");
        var fs = NewCached(mem);

        var before = fs.ListDirectory("/", new DirectoryListOptions());
        Assert.Contains(before, e => e.Name == "a.txt");
        fs.ListDirectory("/", new DirectoryListOptions()); // hit

        mem.SeedFile("/b.txt", "2");
        fs.DeleteFile("/a.txt"); // через декоратор — инвалидация

        var after = fs.ListDirectory("/", new DirectoryListOptions()); // промах
        Assert.DoesNotContain(after, e => e.Name == "a.txt");
        Assert.Contains(after, e => e.Name == "b.txt");
    }

    [Fact]
    public void CreateDirectory_ИнвалидируетВсюЦепочкуПредков()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedDirectory("/x");
        var fs = NewCached(mem);

        fs.GetFileInfo("/x");
        fs.ListDirectory("/", new DirectoryListOptions());
        fs.ListDirectory("/x", new DirectoryListOptions());

        fs.CreateDirectory("/x/y/z"); // цепочка: /x/y/z, /x/y, /x, /

        fs.GetFileInfo("/x"); // снимок /x (содержимое изменилось) — промах
        Assert.True(fs.CacheMisses >= 4, $"misses={fs.CacheMisses}, hits={fs.CacheHits}");
    }

    [Fact]
    public void Move_ИнвалидируетИсходныйИЦелевойПути()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/src.txt", "data");
        var fs = NewCached(mem);

        fs.GetFileInfo("/src.txt");
        fs.Exists("/dst.txt");

        fs.Move("/src.txt", "/dst.txt");

        Assert.Null(fs.GetFileInfo("/src.txt"));   // промах + свежий null
        Assert.NotNull(fs.GetFileInfo("/dst.txt")); // промах + свежий элемент
        Assert.True(fs.CacheMisses >= 4);
    }

    [Fact]
    public void WriteAllText_ИнвалидируетСнимокФайла()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/f.txt", "v1");
        var fs = NewCached(mem);

        var e1 = fs.GetFileInfo("/f.txt");
        fs.WriteAllText("/f.txt", "v2-longer");
        var e2 = fs.GetFileInfo("/f.txt");

        Assert.NotSame(e1, e2);                       // новый снимок, не из кэша
        Assert.NotEqual(e1!.Size, e2!.Size);          // размер изменился
    }

    [Fact]
    public void ЧтениеДанных_НеКэшируется()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/data.txt", "v1");
        var fs = NewCached(mem);

        Assert.Equal("v1", fs.ReadAllText("/data.txt"));
        mem.SeedFile("/data.txt", "v2"); // изменение мимо декоратора
        Assert.Equal("v2", fs.ReadAllText("/data.txt")); // всегда свежо

        Assert.Equal(0, fs.CacheMisses); // чтение не трогает кэш метаданных
    }

    [Fact]
    public void GetRoots_Кэшируются()
    {
        var fs = NewCached();
        var first = fs.GetRoots();
        var second = fs.GetRoots();

        Assert.Same(first, second);
        Assert.Equal(1, fs.CacheHits);
    }

    [Fact]
    public void Invalidate_ПолнаяОчистка()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/f.txt", "x");
        var fs = NewCached(mem);

        fs.GetFileInfo("/f.txt");
        fs.ListDirectory("/", new DirectoryListOptions());

        fs.Invalidate();

        fs.GetFileInfo("/f.txt");
        fs.ListDirectory("/", new DirectoryListOptions());

        Assert.Equal(0, fs.CacheHits);
        Assert.Equal(4, fs.CacheMisses);
        Assert.Equal(1, fs.Invalidations);
    }

    [Fact]
    public void SetAttributes_ИнвалидируетСнимокИСписокРодителя()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedDirectory("/dir");
        mem.SeedFile("/dir/f.txt", "x");
        var fs = NewCached(mem);

        fs.GetFileInfo("/dir/f.txt");
        fs.ListDirectory("/dir", new DirectoryListOptions());
        fs.ListDirectory("/", new DirectoryListOptions());

        fs.SetAttributes("/dir/f.txt", FileAttributes.Hidden);

        var info = fs.GetFileInfo("/dir/f.txt");
        Assert.True(info!.IsHidden);
        // снимок файла и список его каталога обновлены (промахи)
        Assert.True(fs.CacheMisses >= 3);
    }

    [Fact]
    public void OpenWrite_ПослеDispose_ИнвалидируетКэш()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedFile("/f.txt", "old");
        var fs = NewCached(mem);

        fs.GetFileInfo("/f.txt"); // снимок закэширован

        using (var stream = fs.OpenWrite("/f.txt"))
        {
            var data = System.Text.Encoding.UTF8.GetBytes("new content");
            stream.Write(data, 0, data.Length);
        } // dispose фиксирует запись и инвалидирует

        var info = fs.GetFileInfo("/f.txt");
        Assert.NotNull(info);
        Assert.Equal("new content", fs.ReadAllText("/f.txt"));
    }

    [Fact]
    public void НулевойTtl_Отвергается()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CachingFileSystem(new InMemoryFileSystem(), ttlMs: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CachingFileSystem(new InMemoryFileSystem(), ttlMs: -1));
    }

    [Fact]
    public void ПроксиСвойстваВозможностей_Пробрасываются()
    {
        var fs = NewCached();
        Assert.True(fs.SupportsPosixPaths);      // InMemory — POSIX
        Assert.True(fs.SupportsUnixPermissions);
        Assert.True(fs.Capabilities.Has(FsCapabilityKind.PosixPaths));
        Assert.Same(fs.Inner, ((CachingFileSystem)fs).Inner);
    }
}