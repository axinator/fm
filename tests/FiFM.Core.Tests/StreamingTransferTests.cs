namespace FiFM.Core.Tests;

/// <summary>
/// Тесты VFS-03: потоковая передача без временных файлов и без загрузки
/// файлов целиком в память (OpenRead/OpenWrite + потоковое копирование).
/// </summary>
public class StreamingTransferTests
{
    private static readonly DirectoryListOptions All = new();

    // ==================== OpenWrite: адаптер по умолчанию ====================

    [Fact]
    public void OpenWrite_AdapterByDefault_CommitsOnDispose()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/out");

        // Адаптер буферизует и фиксирует через WriteAllBytes при disposal
        using (var stream = fs.OpenWrite("/out/note.txt"))
        {
            stream.Write(System.Text.Encoding.UTF8.GetBytes("привет"));
        }

        Assert.True(fs.Exists("/out/note.txt"));
        Assert.Equal("привет", fs.ReadAllText("/out/note.txt"));
    }

    [Fact]
    public void OpenWrite_RealFileSystem_StreamsToDisk()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_stream_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var fs = new RealFileSystem();
            var path = Path.Combine(dir, "data.bin");

            // Запись крупного файла потоком, без буферизации всего файла
            var expected = new byte[512 * 1024];
            new Random(42).NextBytes(expected);
            using (var stream = fs.OpenWrite(path))
            {
                stream.Write(expected);
            }

            Assert.Equal(expected, fs.ReadAllBytes(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ==================== Потоковое копирование между ФС ====================

    [Fact]
    public void TransferCross_LargeFile_StreamsCorrectly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_stream_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Файл крупнее буфера копирования (64 КБ) — проверяем полную передачу
            var data = new byte[300 * 1024];
            new Random(7).NextBytes(data);
            var local = new RealFileSystem();
            File.WriteAllBytes(Path.Combine(dir, "big.bin"), data);

            var remote = new InMemoryFileSystem();
            remote.CreateDirectory("/upload");
            var ops = new FileOperations(local);

            var entries = local.ListDirectory(dir, All);
            var result = ops.TransferCross(entries, local, remote, "/upload",
                overwrite: false, deleteSource: false);

            Assert.True(result.Succeeded);
            Assert.Equal(data, remote.ReadAllBytes("/upload/big.bin"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TransferCross_DirectoryTree_StreamsAllFiles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_stream_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "A");
            File.WriteAllText(Path.Combine(dir, "sub", "b.txt"), "B");

            var local = new RealFileSystem();
            var remote = new InMemoryFileSystem();
            remote.CreateDirectory("/dst");
            var ops = new FileOperations(local);

            var entries = local.ListDirectory(dir, All);
            var result = ops.TransferCross(entries, local, remote, "/dst",
                overwrite: false, deleteSource: false);

            Assert.True(result.Succeeded);
            Assert.Equal("A", remote.ReadAllText("/dst/a.txt"));
            Assert.Equal("B", remote.ReadAllText("/dst/sub/b.txt"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TransferCross_ByteProgress_ReportsSizes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_stream_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var data = new byte[150 * 1024]; // крупнее буфера 64 КБ
            new Random(11).NextBytes(data);
            var local = new RealFileSystem();
            File.WriteAllBytes(Path.Combine(dir, "blob.bin"), data);

            var remote = new InMemoryFileSystem();
            remote.CreateDirectory("/upload");
            var ops = new FileOperations(local);

            var reports = new List<OperationProgress>();
            var entries = local.ListDirectory(dir, All);
            var result = ops.TransferCross(entries, local, remote, "/upload",
                overwrite: false, deleteSource: false,
                byteProgress: p => reports.Add(p));

            Assert.True(result.Succeeded);
            Assert.NotEmpty(reports);
            // Последний отчёт — полный размер файла
            Assert.Equal(data.Length, reports[^1].Processed);
            Assert.Equal(data.Length, reports[^1].Total);
            // Промежуточные отчёты не превосходят итог
            Assert.All(reports, r => Assert.True(r.Processed <= r.Total));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TransferCross_NoOverwrite_ExistingFileFails()
    {
        var remote = new InMemoryFileSystem();
        remote.CreateDirectory("/upload");
        remote.CreateFile("/upload/x.txt");
        remote.WriteAllBytes("/upload/x.txt", System.Text.Encoding.UTF8.GetBytes("старое"));

        var dir = Path.Combine(Path.GetTempPath(), "fifm_stream_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "x.txt"), "новое");
            var local = new RealFileSystem();
            var ops = new FileOperations(local);

            var entries = local.ListDirectory(dir, All);
            var result = ops.TransferCross(entries, local, remote, "/upload",
                overwrite: false, deleteSource: false);

            Assert.False(result.Succeeded);
            // Существующий файл не перезаписан
            Assert.Equal("старое", remote.ReadAllText("/upload/x.txt"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}