using FiFM.Core;
using FiFM.Core.Remote;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты части 2 этапа 13: смена файловой системы панели, перенос
/// между разными ФС, сохранение параметров подключений в конфигурации
/// и замена панели в наборе вкладок.
/// </summary>
public class RemotePanelTests
{
    private static readonly DirectoryListOptions All = new(ShowHidden: true);

    // ==================== PanelModel.SwapFileSystem ====================

    [Fact]
    public void SwapFileSystem_NavigatesToRemoteRoot()
    {
        // Исходная панель — на in-memory ФС (эмуляция «локальной»)
        var local = new InMemoryFileSystem();
        local.CreateDirectory("/local");
        var model = new PanelModel(local, "/local");
        Assert.Equal("/local", model.CurrentPath);

        // Новая ФС с другим содержимым — панель переходит в её корень
        var remote = new InMemoryFileSystem();
        remote.CreateDirectory("/remote");
        remote.CreateDirectory("/remote/data");
        remote.CreateFile("/remote/file.txt");

        model.SwapFileSystem(remote, "/");

        Assert.Equal("/", model.CurrentPath);
        Assert.Same(remote, model.FileSystem);
        var names = model.Entries.Select(e => e.Name).ToList();
        Assert.Contains("remote", names);
        Assert.DoesNotContain("local", names);
    }

    [Fact]
    public void SwapFileSystem_MissingPath_FallsBackToRoot()
    {
        var local = new InMemoryFileSystem();
        local.CreateDirectory("/a");
        var model = new PanelModel(local, "/a");

        var remote = new InMemoryFileSystem();
        remote.CreateDirectory("/srv");

        // Запрошенного каталога нет — панель встаёт в корень новой ФС
        model.SwapFileSystem(remote, "/missing");
        Assert.Equal("/", model.CurrentPath);
    }

    [Fact]
    public void SwapFileSystem_RemembersViewOptions()
    {
        var local = new InMemoryFileSystem();
        local.CreateDirectory("/x");
        var model = new PanelModel(local, "/x");
        model.ShowHidden = true;
        model.FilterMask = "*.txt";

        var remote = new InMemoryFileSystem();
        remote.CreateFile("/r.txt");
        remote.CreateFile("/r.log");

        model.SwapFileSystem(remote, "/");

        // Опции отображения (скрытые файлы, фильтр) сохраняются
        Assert.True(model.ShowHidden);
        Assert.Equal("*.txt", model.FilterMask);
        Assert.All(model.Entries, e => Assert.Equal("r.txt", e.Name));
    }

    [Fact]
    public void SupportsPosixPaths_LocalFalseInMemoryTrue()
    {
        // Локальная ФС — пути ОС; in-memory эмулирует POSIX-сервер (корень «/»)
        Assert.False(((IFileSystem)new RealFileSystem()).SupportsPosixPaths);
        Assert.True(((IFileSystem)new InMemoryFileSystem()).SupportsPosixPaths);
    }

    // ==================== FileOperations на POSIX-пути ====================

    [Fact]
    public void CreateDirectory_RemoteFs_UsesSlashSeparator()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/home/user");
        var ops = new FileOperations(fs);

        var result = ops.CreateDirectory("/home/user", "docs");

        Assert.True(result.Succeeded);
        Assert.True(fs.IsDirectory("/home/user/docs"));
    }

    [Fact]
    public void Rename_RemoteFs_UsesFileSystemMove()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/home");
        fs.CreateFile("/home/old.txt");
        var ops = new FileOperations(fs);

        var result = ops.Rename("/home/old.txt", "new.txt");

        Assert.True(result.Succeeded);
        Assert.False(fs.Exists("/home/old.txt"));
        Assert.True(fs.Exists("/home/new.txt"));
    }

    [Fact]
    public void Copy_RemoteFs_CopiesWithSlashPaths()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        fs.WriteAllText("/src/a.txt", "hello world");
        var ops = new FileOperations(fs);

        var entries = fs.ListDirectory("/src", All);
        var result = ops.Copy(entries, "/dst", overwrite: false);

        Assert.True(result.Succeeded);
        Assert.True(fs.Exists("/dst/a.txt"));
        Assert.Equal("hello world", fs.ReadAllText("/dst/a.txt"));
    }

    [Fact]
    public void Move_RemoteFs_RenamesViaFileSystem()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/a.txt");
        var ops = new FileOperations(fs);

        var entries = fs.ListDirectory("/src", All);
        var result = ops.Move(entries, "/dst", overwrite: false);

        Assert.True(result.Succeeded);
        Assert.True(fs.Exists("/dst/a.txt"));
        Assert.False(fs.Exists("/src/a.txt"));
    }

    [Fact]
    public void Delete_RemoteFs_DeletesRecursively()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/home/user/sub");
        fs.CreateFile("/home/user/sub/f.txt");
        var ops = new FileOperations(fs);

        var entries = fs.ListDirectory("/home/user", All);
        var result = ops.Delete(entries);

        Assert.True(result.Succeeded);
        Assert.False(fs.Exists("/home/user/sub"));
    }

    // ==================== TransferCross: локальная ↔ удалённая ====================

    [Fact]
    public void TransferCross_LocalToRemote_CopiesAndKeepsSource()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_xfer_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "note.txt"), "from local");
            var local = new RealFileSystem();
            var remote = new InMemoryFileSystem();
            remote.CreateDirectory("/upload");
            var ops = new FileOperations(local);

            var entries = local.ListDirectory(dir, All);
            var result = ops.TransferCross(entries, local, remote, "/upload",
                overwrite: false, deleteSource: false);

            Assert.True(result.Succeeded);
            Assert.True(remote.Exists("/upload/note.txt"));
            Assert.Equal("from local", remote.ReadAllText("/upload/note.txt"));
            // Локальный источник нетронут
            Assert.True(File.Exists(Path.Combine(dir, "note.txt")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TransferCross_RemoteToLocal_WithDelete_MovesRemoteFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_xfer_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var remote = new InMemoryFileSystem();
            remote.CreateDirectory("/data");
            remote.CreateFile("/data/report.txt");
            var local = new RealFileSystem();
            var ops = new FileOperations(local);

            var entries = remote.ListDirectory("/data", All);
            var result = ops.TransferCross(entries, remote, local, dir,
                overwrite: false, deleteSource: true);

            Assert.True(result.Succeeded);
            Assert.True(File.Exists(Path.Combine(dir, "report.txt")));
            // Источник на удалённой ФС удалён
            Assert.False(remote.Exists("/data/report.txt"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TransferCross_MissingTargetDir_Fails()
    {
        var remote = new InMemoryFileSystem();
        remote.CreateFile("/f.txt");
        var local = new RealFileSystem();
        var ops = new FileOperations(local);

        var entries = remote.ListDirectory("/", All);
        var result = ops.TransferCross(entries, remote, local, "/no-such-dir",
            overwrite: false, deleteSource: false);

        Assert.False(result.Succeeded);
        Assert.Single(result.Errors);
    }

    // ==================== AppConfig: сохранение подключений ====================

    [Fact]
    public void AppConfig_RemoteConnections_SerializeAndClone()
    {
        var config = new AppConfig();
        config.RemoteConnections.Add(new RemoteFsConfig
        {
            Protocol = FsProtocol.Sftp,
            Host = "server.example.com",
            Port = 2222,
            Path = "/srv",
            User = "deploy",
        });

        var clone = config.Clone();
        Assert.Single(clone.RemoteConnections);
        Assert.Equal(FsProtocol.Sftp, clone.RemoteConnections[0].Protocol);
        Assert.Equal("server.example.com", clone.RemoteConnections[0].Host);

        // Копия независима
        clone.RemoteConnections[0].Host = "other";
        Assert.Equal("server.example.com", config.RemoteConnections[0].Host);
    }

    [Fact]
    public void JsonConfigStore_PersistsRemoteConnections_WithoutPassword()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_cfg_" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var store = new JsonConfigStore(path);
            var config = new AppConfig();
            config.RemoteConnections.Add(new RemoteFsConfig
            {
                Protocol = FsProtocol.Ftps,
                Host = "ftp.example.com",
                User = "bob",
            });
            store.Save(config);

            var loaded = store.Load();
            Assert.Single(loaded.RemoteConnections);
            Assert.Equal(FsProtocol.Ftps, loaded.RemoteConnections[0].Protocol);
            Assert.Equal("ftp.example.com", loaded.RemoteConnections[0].Host);
            // Пароль в конфигурации не хранится в принципе
            var json = File.ReadAllText(path);
            Assert.DoesNotContain("assword", json, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ==================== TabSetModel.SwapPanel ====================

    [Fact]
    public void TabSet_SwapPanel_CapturesNewState()
    {
        var local = new InMemoryFileSystem();
        local.CreateDirectory("/l1");
        var localRight = new InMemoryFileSystem();
        localRight.CreateDirectory("/r1");
        var leftModel = new PanelModel(local, "/l1");
        var rightModel = new PanelModel(localRight, "/r1");
        var tabs = new TabSetModel(leftModel, rightModel);
        Assert.Single(tabs.Tabs);

        // Заменяем левую панель на «удалённую» (вторую in-memory ФС)
        var remote = new InMemoryFileSystem();
        remote.CreateDirectory("/remote");
        var newLeft = new PanelModel(remote, "/remote");
        tabs.SwapPanel(newLeft, isLeft: true);

        // Текущая вкладка запомнила новый путь левой панели
        Assert.Equal("/remote", tabs.Active.LeftPath);
        Assert.Equal("/r1", tabs.Active.RightPath);
    }

    [Fact]
    public void FsProviderFactory_LocalAndRemote_Supported()
    {
        var factory = new FsProviderFactory();
        Assert.NotNull(factory.GetProvider(FsProtocol.Ftp));
        Assert.NotNull(factory.GetProvider(FsProtocol.Ftps));
        Assert.NotNull(factory.GetProvider(FsProtocol.Sftp));
        Assert.NotNull(factory.GetProvider(FsProtocol.Local));
    }
}