namespace FiFM.Core.Tests;

using FiFM.Core.Trash;

/// <summary>Фиктивный бэкенд корзины: записывает вызовы, не трогая диск.</summary>
file sealed class FakeTrashBackend : ITrashBackend
{
    public List<string> Sent { get; } = [];
    public bool Supported { get; set; } = true;
    public bool IsSupported => Supported;

    public void SendToTrash(string path)
    {
        if (!Supported) throw new NotSupportedException();
        Sent.Add(path);
    }
}

/// <summary>
/// Тесты OPS-04: удаление в корзину — маршрутизация через ITrashBackend,
/// проверка существования через IFileSystem, откат к обычному удалению.
/// </summary>
public class TrashServiceTests
{
    [Fact]
    public void SendToTrash_Exists_CheckedViaFileSystem()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/docs");
        fs.CreateFile("/docs/report.txt");
        var backend = new FakeTrashBackend();
        var trash = new TrashService(fs, backend);

        trash.SendToTrash("/docs/report.txt");
        Assert.Equal(["/docs/report.txt"], backend.Sent);
    }

    [Fact]
    public void SendToTrash_MissingPath_ThrowsFileNotFound()
    {
        var fs = new InMemoryFileSystem();
        var trash = new TrashService(fs, new FakeTrashBackend());

        Assert.Throws<FileNotFoundException>(() => trash.SendToTrash("/nope.txt"));
    }

    [Fact]
    public void IsSupported_ReflectsBackend()
    {
        var fs = new InMemoryFileSystem();
        var backend = new FakeTrashBackend { Supported = false };
        var trash = new TrashService(fs, backend);
        Assert.False(trash.IsSupported);
    }

    [Fact]
    public void UnsupportedBackend_ThrowsNotSupported()
    {
        var backend = new UnsupportedTrashBackend();
        Assert.False(backend.IsSupported);
        Assert.Throws<NotSupportedException>(() => backend.SendToTrash("/x"));
    }

    [Fact]
    public void Delete_WithTrash_SendsToBackend_notDirectDelete()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/a.txt");
        fs.CreateFile("/b.txt");
        var backend = new FakeTrashBackend();
        var ops = new FileOperations(fs, new TrashService(fs, backend));

        var entries = fs.ListDirectory("/", new DirectoryListOptions());
        var result = ops.Delete(entries, toTrash: true);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.ProcessedCount);
        // В корзины ушли оба файла, из ФС удалено не было (корзина — отдельный бэкенд)
        Assert.Contains("/a.txt", backend.Sent);
        Assert.Contains("/b.txt", backend.Sent);
    }

    [Fact]
    public void Delete_WithTrashUnsupported_FallsBackToPermanentDelete()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/a.txt");
        var backend = new FakeTrashBackend { Supported = false };
        var ops = new FileOperations(fs, new TrashService(fs, backend));

        var entries = fs.ListDirectory("/", new DirectoryListOptions());
        var result = ops.Delete(entries, toTrash: true);

        Assert.True(result.Succeeded);
        Assert.Empty(backend.Sent);          // корзина не использовалась
        Assert.False(fs.Exists("/a.txt"));   // файлово удалён
    }

    [Fact]
    public void Delete_WithoutTrash_Flag_PermanentDelete()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateFile("/a.txt");
        var backend = new FakeTrashBackend();
        var ops = new FileOperations(fs, new TrashService(fs, backend));

        var entries = fs.ListDirectory("/", new DirectoryListOptions());
        var result = ops.Delete(entries); // toTrash по умолчанию false

        Assert.True(result.Succeeded);
        Assert.Empty(backend.Sent);
        Assert.False(fs.Exists("/a.txt"));
    }

    [Fact]
    public void WindowsBackend_SupportedOnlyOnWindows()
    {
        var backend = new WindowsTrashBackend();
        // На текущей платформе флаг должен соответствовать ОС
        Assert.Equal(OperatingSystem.IsWindows(), backend.IsSupported);
    }

    [Fact]
    public void LinuxBackend_SupportedOnLinuxAndMacOS()
    {
        var backend = new LinuxTrashBackend();
        Assert.Equal(
            OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(),
            backend.IsSupported);
    }
}