using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class PollingChangeWatcherTests
{
    private static (InMemoryFileSystem Fs, string Dir) MakeFs(params string[] files)
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/watch");
        foreach (var f in files) fs.WriteAllText($"/watch/{f}", f);
        return (fs, "/watch");
    }

    [Fact]
    public void Constructor_MissingDirectory_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<DirectoryNotFoundException>(() => new PollingChangeWatcher(fs, "/nope"));
    }

    [Fact]
    public void Poll_DetectsCreatedFile()
    {
        var (fs, dir) = MakeFs("a.txt");
        using var watcher = new PollingChangeWatcher(fs, dir);
        watcher.Poll(); // первичный снимок — без событий

        fs.WriteAllText("/watch/b.txt", "new");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);

        watcher.Poll();
        Assert.Single(events);
        Assert.Equal(ChangeKind.Created, events[0].Kind);
        Assert.Equal("b.txt", events[0].Path);
        Assert.False(events[0].IsDirectory);
    }

    [Fact]
    public void Poll_DetectsDeletedFile()
    {
        var (fs, dir) = MakeFs("a.txt");
        using var watcher = new PollingChangeWatcher(fs, dir);
        watcher.Poll();

        fs.DeleteFile("/watch/a.txt");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);

        watcher.Poll();
        Assert.Single(events);
        Assert.Equal(ChangeKind.Deleted, events[0].Kind);
        Assert.Equal("a.txt", events[0].Path);
    }

    [Fact]
    public void Poll_DetectsModifiedContent()
    {
        var (fs, dir) = MakeFs("a.txt");
        using var watcher = new PollingChangeWatcher(fs, dir);
        watcher.Poll();

        // Модификация файла: перезапись меняет содержимое и дату
        fs.WriteAllText("/watch/a.txt", "longer content here");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);

        watcher.Poll();
        Assert.Contains(events, e => e.Kind == ChangeKind.Modified && e.Path == "a.txt");
    }

    [Fact]
    public void Poll_DetectsCreatedDirectory()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/watch");
        using var watcher = new PollingChangeWatcher(fs, "/watch");
        watcher.Poll(); // инициализация снимка (пустой каталог)

        fs.CreateDirectory("/watch/sub");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);

        watcher.Poll();
        Assert.Single(events);
        Assert.Equal(ChangeKind.Created, events[0].Kind);
        Assert.True(events[0].IsDirectory);
    }

    [Fact]
    public void Poll_DetectsDeletedDirectory()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/watch/sub");
        using var watcher = new PollingChangeWatcher(fs, "/watch");
        watcher.Poll();

        fs.DeleteDirectory("/watch/sub");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);

        watcher.Poll();
        Assert.Single(events);
        Assert.Equal(ChangeKind.Deleted, events[0].Kind);
        Assert.True(events[0].IsDirectory);
    }

    [Fact]
    public void Poll_RenameDetectedAsRenamed()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/watch");
        fs.WriteAllText("/watch/old.txt", "same");
        using var watcher = new PollingChangeWatcher(fs, "/watch");
        watcher.Poll();

        fs.Move("/watch/old.txt", "/watch/new.txt");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);

        watcher.Poll();
        var rename = Assert.Single(events, e => e.Kind == ChangeKind.Renamed);
        Assert.Equal("old.txt", rename.OldPath);
        Assert.Equal("new.txt", rename.Path);
    }

    [Fact]
    public void Poll_NoChanges_NoEvents()
    {
        var (fs, dir) = MakeFs("a.txt", "b.txt");
        using var watcher = new PollingChangeWatcher(fs, dir);
        // Первый Poll инициализирует снимок
        watcher.Poll();

        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);
        // Второй Poll без изменений — событий нет
        watcher.Poll();

        Assert.Empty(events);
        Assert.Equal(0, watcher.ChangeCount);
    }

    [Fact]
    public void ChangeCount_Accumulates()
    {
        var (fs, dir) = MakeFs("a.txt");
        using var watcher = new PollingChangeWatcher(fs, dir);
        watcher.Poll();

        fs.WriteAllText("/watch/b.txt", "1");
        watcher.Poll();
        fs.WriteAllText("/watch/c.txt", "1");
        watcher.Poll();

        Assert.Equal(2, watcher.ChangeCount);
    }

    [Fact]
    public void StartStop_WorksWithoutErrors()
    {
        var (fs, dir) = MakeFs("a.txt");
        using var watcher = new PollingChangeWatcher(fs, dir, TimeSpan.FromMilliseconds(10));
        watcher.Start();
        watcher.Start(); // повторный Start не создаёт второй таймер
        Thread.Sleep(50);
        watcher.Stop();
        watcher.Stop(); // повторный Stop безопасен
    }

    [Fact]
    public void Poll_AfterDispose_StopsTimer()
    {
        var (fs, dir) = MakeFs();
        var watcher = new PollingChangeWatcher(fs, dir, TimeSpan.FromMilliseconds(10));
        watcher.Start();
        watcher.Dispose();
        watcher.Dispose(); // повторный Dispose безопасен
        // Таймер остановлен — приложение не падает
    }

    [Fact]
    public void Poll_WorksOnRemoteLikeFileSystem()
    {
        // Виртуальная ФС как «сеть»: наблюдатель универсален
        var inner = new InMemoryFileSystem();
        inner.CreateDirectory("/remote");
        inner.WriteAllText("/remote/x.txt", "data");
        var virtualFs = new VirtualFolderFileSystem([new("M", inner, "/remote")]);

        using var watcher = new PollingChangeWatcher(virtualFs, "/M");
        watcher.Poll();

        inner.WriteAllText("/remote/y.txt", "new");
        var events = new List<FileSystemChangeEventArgs>();
        watcher.Changed += (_, e) => events.Add(e);
        watcher.Poll();

        Assert.Single(events);
        Assert.Equal(ChangeKind.Created, events[0].Kind);
    }
}