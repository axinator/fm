namespace FiFM.Core.Tests;

/// <summary>
/// Тесты OPS-09: атомарность записи (временный файл + атомарная замена),
/// сохранность целевого файла при сбое, обработка ошибок поэлементно.
/// </summary>
public class AtomicWriterTests
{
    [Fact]
    public void Write_CreatesDestination_NoTempLeftovers()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/out");

        AtomicWriter.Write(fs, "/out/a.txt", s => s.Write([1, 2, 3]), overwrite: false);

        Assert.True(fs.Exists("/out/a.txt"));
        Assert.Equal([1, 2, 3], fs.ReadAllBytes("/out/a.txt"));
        // Временных файлов не осталось
        Assert.DoesNotContain(fs.ListDirectory("/out", new DirectoryListOptions()),
            e => e.Name.Contains(".tmp-"));
    }

    [Fact]
    public void Write_Failure_DestinationUntouched_TempRemoved()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/out");

        Assert.Throws<InvalidOperationException>(() =>
            AtomicWriter.Write(fs, "/out/a.txt", s =>
            {
                s.Write([1, 2]);
                throw new InvalidOperationException("сбой записи");
            }, overwrite: false));

        Assert.False(fs.Exists("/out/a.txt")); // целевой не создан
        Assert.DoesNotContain(fs.ListDirectory("/out", new DirectoryListOptions()),
            e => e.Name.Contains(".tmp-"));    // временный удалён
    }

    [Fact]
    public void Write_Existing_NoOverwrite_Throws()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/out");
        fs.CreateFile("/out/a.txt");
        fs.WriteAllBytes("/out/a.txt", [9, 9]);

        Assert.Throws<IOException>(() =>
            AtomicWriter.Write(fs, "/out/a.txt", s => s.Write([1]), overwrite: false));

        // Существующий файл не тронут
        Assert.Equal([9, 9], fs.ReadAllBytes("/out/a.txt"));
    }

    [Fact]
    public void Write_Existing_Overwrite_ReplacesAtomically()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/out");
        fs.CreateFile("/out/a.txt");
        fs.WriteAllBytes("/out/a.txt", [9, 9, 9]);

        AtomicWriter.Write(fs, "/out/a.txt", s => s.Write([1, 2]), overwrite: true);

        Assert.Equal([1, 2], fs.ReadAllBytes("/out/a.txt"));
    }

    [Fact]
    public void TransferCross_SourceReadFails_NoPartialDestination()
    {
        // Источник без файла: OpenRead выбросит исключение до записи в приёмник
        var source = new InMemoryFileSystem();
        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/upload");
        var ops = new FileOperations(source);

        var ghost = new FileEntry { Name = "ghost.txt", FullPath = "/upload/ghost.txt", IsDirectory = false, Size = 10 };
        var result = ops.TransferCross([ghost], source, dest, "/upload",
            overwrite: false, deleteSource: false);

        Assert.False(result.Succeeded);
        Assert.Single(result.Errors);
        // Целевой файл не создан (атомарность), временных файлов нет
        Assert.False(dest.Exists("/upload/ghost.txt"));
        Assert.DoesNotContain(dest.ListDirectory("/upload", new DirectoryListOptions()),
            e => e.Name.Contains(".tmp-"));
    }

    [Fact]
    public void Move_WithOverwrite_ReplacesDestination()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/d");
        fs.CreateFile("/d/src.txt");
        fs.CreateFile("/d/dst.txt");
        fs.WriteAllBytes("/d/dst.txt", [0]);

        fs.Move("/d/src.txt", "/d/dst.txt", overwrite: true);

        Assert.False(fs.Exists("/d/src.txt"));
        Assert.True(fs.Exists("/d/dst.txt"));
    }
}