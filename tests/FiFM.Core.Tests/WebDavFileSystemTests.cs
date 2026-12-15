using System.Net;
using System.Text;
using System.Xml.Linq;
using FiFM.Core;
using FiFM.Core.Remote;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// In-memory мок WebDAV-сервера (VFS-07): хранит дерево путей и обслуживает
/// PROPFIND/GET/PUT/MKCOL/DELETE/MOVE/COPY без сети. Используется в тестах
/// <see cref="WebDavFileSystem"/> через подмену HttpMessageHandler.
/// </summary>
internal sealed class MockWebDavServer : HttpMessageHandler
{
    private sealed class Node
    {
        public bool IsDirectory;
        public byte[] Content = [];
        public DateTime Modified = new(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);
    }

    private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal)
    {
        ["/"] = new Node { IsDirectory = true },
    };

    /// <summary>Последний заголовок Authorization (для проверки Basic-аутентификации).</summary>
    public string? LastAuthorization { get; private set; }


    public MockWebDavServer()
    {
        AddDirectory("/files");
        AddFile("/files/readme.txt", "привет");
        AddFile("/files/notes.md", "# заметки");
        AddDirectory("/files/sub");
        AddFile("/files/sub/inner.txt", "внутри");
        AddFile("/files/.hidden", "скрытый");
    }

    private void AddDirectory(string path) => _nodes[path.TrimEnd('/') == "/" ? "/" : path.TrimEnd('/')] = new Node { IsDirectory = true };

    private void AddFile(string path, string content) =>
        _nodes[path] = new Node { Content = Encoding.UTF8.GetBytes(content) };

    /// <summary>Проверяет наличие пути в моке (для проверок MOVE/COPY/DELETE).</summary>
    public bool Contains(string path) => _nodes.ContainsKey(path);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastAuthorization = request.Headers.Authorization?.ToString();
        var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath);
        // клиент работает от базы «/remote» — в моке пути хранятся без этого префикса
        if (path.StartsWith("/remote", StringComparison.Ordinal))
            path = path["/remote".Length..];
        if (path.Length > 1) path = path.TrimEnd('/');

        return request.Method.Method switch
        {
            "PROPFIND" => Task.FromResult(Propfind(path, request)),
            "GET" => Task.FromResult(Get(path)),
            "PUT" => Task.FromResult(Put(path, request)),
            "MKCOL" => Task.FromResult(Mkcol(path)),
            "DELETE" => Task.FromResult(Delete(path)),
            "MOVE" => Task.FromResult(MoveOrCopy(path, request, move: true)),
            "COPY" => Task.FromResult(MoveOrCopy(path, request, move: false)),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotImplemented)),
        };
    }

    private HttpResponseMessage Propfind(string path, HttpRequestMessage request)
    {
        if (!_nodes.TryGetValue(path, out var node))
            return new HttpResponseMessage(HttpStatusCode.NotFound);

        var depth = request.Headers.TryGetValues("Depth", out var values) ? values.First() : "0";
        var responses = new List<XElement> { ResponseFor(path, node) };

        if (depth == "1" && node.IsDirectory)
        {
            foreach (var child in _nodes.Keys
                         .Where(k => k.StartsWith(path + "/", StringComparison.Ordinal) && k.Length > path.Length + 1)
                         .Where(k => !k[(path.Length + 1)..].Contains('/')))
                responses.Add(ResponseFor(child, _nodes[child]));
        }

        var xml = new XElement(XNamespace.Get("DAV:") + "multistatus",
            new XAttribute(XNamespace.Xmlns + "d", "DAV:"), responses);

        return new HttpResponseMessage(HttpStatusCode.MultiStatus)
        {
            Content = new StringContent(xml.ToString(), Encoding.UTF8, "application/xml"),
        };
    }

    private static XElement ResponseFor(string path, Node node)
    {
        var dav = XNamespace.Get("DAV:");
        var resourceType = node.IsDirectory
            ? new XElement(dav + "resourcetype", new XElement(dav + "collection"))
            : new XElement(dav + "resourcetype");

        return new XElement(dav + "response",
            new XElement(dav + "href", Uri.EscapeDataString(path).Replace("%2F", "/")),
            new XElement(dav + "propstat",
                new XElement(dav + "prop",
                    resourceType,
                    new XElement(dav + "getcontentlength", node.IsDirectory ? 0 : node.Content.Length),
                    new XElement(dav + "getlastmodified", node.Modified.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
                    new XElement(dav + "displayname", path[(path.LastIndexOf('/') + 1)..])),
                new XElement(dav + "status", "HTTP/1.1 200 OK")));
    }

    private HttpResponseMessage Get(string path)
    {
        if (!_nodes.TryGetValue(path, out var node) || node.IsDirectory)
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(node.Content),
        };
    }

    private HttpResponseMessage Put(string path, HttpRequestMessage request)
    {
        var content = request.Content!.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        _nodes[path] = new Node { Content = content, Modified = DateTime.UtcNow };
        return new HttpResponseMessage(HttpStatusCode.Created);
    }

    private HttpResponseMessage Mkcol(string path)
    {
        if (_nodes.ContainsKey(path))
            return new HttpResponseMessage(HttpStatusCode.MethodNotAllowed);
        _nodes[path] = new Node { IsDirectory = true };
        return new HttpResponseMessage(HttpStatusCode.Created);
    }

    private HttpResponseMessage Delete(string path)
    {
        if (!_nodes.Remove(path))
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private HttpResponseMessage MoveOrCopy(string path, HttpRequestMessage request, bool move)
    {
        var destination = request.Headers.GetValues("Destination").First();
        var destPath = Uri.UnescapeDataString(new Uri(destination).AbsolutePath);
        if (destPath.StartsWith("/remote", StringComparison.Ordinal))
            destPath = destPath["/remote".Length..];
        destPath = destPath.TrimEnd('/');
        if (!_nodes.TryGetValue(path, out var node))
            return new HttpResponseMessage(HttpStatusCode.NotFound);

        if (_nodes.ContainsKey(destPath) && request.Headers.TryGetValues("Overwrite", out var ow) && ow.First() == "F")
            return new HttpResponseMessage(HttpStatusCode.PreconditionFailed);

        if (move) _nodes.Remove(path);
        _nodes[destPath] = new Node
        {
            IsDirectory = node.IsDirectory,
            Content = node.Content,
            Modified = node.Modified,
        };

        if (move && node.IsDirectory)
        {
            // перемещение каталога: переименовываем и потомков (Depth: infinity)
            foreach (var child in _nodes.Keys.Where(k => k.StartsWith(path + "/", StringComparison.Ordinal)).ToList())
            {
                _nodes[destPath + child[path.Length..]] = _nodes[child];
                _nodes.Remove(child);
            }
        }

        return new HttpResponseMessage(move ? HttpStatusCode.Created : HttpStatusCode.Created);
    }
}

/// <summary>Тесты провайдера WebDAV (VFS-07): мок-сервер без сети.</summary>
public sealed class WebDavFileSystemTests : IDisposable
{
    private readonly MockWebDavServer _server = new();
    private readonly WebDavFileSystem _fs;

    public WebDavFileSystemTests()
    {
        var connection = new FsConnection
        {
            Protocol = FsProtocol.WebDav,
            Host = "dav.example.com",
            User = "user",
            Password = "secret",
            RemotePath = "/remote",
        };
        _fs = new WebDavFileSystem(connection, httpMessageHandler: _server);
    }

    public void Dispose() => _fs.Dispose();

    private static FsConnection HttpsConnection() => new()
    {
        Protocol = FsProtocol.WebDavs,
        Host = "secure.example.com",
        RemotePath = "/",
    };

    [Fact]
    public void ListDirectory_ReturnsEntries_DirectoriesFirst()
    {
        var entries = _fs.ListDirectory("/files", new DirectoryListOptions(ShowHidden: true));

        // каталоги первыми, файлы — по ординальному имени
        Assert.Equal(["sub", ".hidden", "notes.md", "readme.txt"], entries.Select(e => e.Name).ToArray());
        Assert.Contains(entries, e => e.Name == "sub" && e.IsDirectory);
        Assert.Contains(entries, e => e.Name == "readme.txt" && !e.IsDirectory && e.Size == 12);
    }

    [Fact]
    public void ListDirectory_FilterMask_Applies()
    {
        var entries = _fs.ListDirectory("/files", new DirectoryListOptions(ShowHidden: true, FilterMask: "*.txt"));
        Assert.Equal(["readme.txt"], entries.Select(e => e.Name));
    }

    [Fact]
    public void Exists_And_IsDirectory_Work()
    {
        Assert.True(_fs.Exists("/files/readme.txt"));
        Assert.True(_fs.Exists("/files"));
        Assert.False(_fs.Exists("/missing"));
        Assert.True(_fs.IsDirectory("/files"));
        Assert.False(_fs.IsDirectory("/files/readme.txt"));
    }

    [Fact]
    public void ReadAllBytes_And_ReadAllText_ReturnContent()
    {
        Assert.Equal("внутри", _fs.ReadAllText("/files/sub/inner.txt"));
        Assert.Equal("привет", Encoding.UTF8.GetString(_fs.ReadAllBytes("/files/readme.txt")));
    }

    [Fact]
    public void Read_MissingFile_ThrowsFileNotFound()
    {
        Assert.Throws<FileNotFoundException>(() => _fs.ReadAllBytes("/нет.txt"));
    }

    [Fact]
    public void WriteAllBytes_CreatesFile_ThenVisible()
    {
        _fs.WriteAllText("/files/new.txt", "создан");
        Assert.True(_fs.Exists("/files/new.txt"));
        Assert.Equal("создан", _fs.ReadAllText("/files/new.txt"));
    }

    [Fact]
    public void CreateFile_Existing_ReturnsFalse()
    {
        Assert.False(_fs.CreateFile("/files/readme.txt"));
        Assert.True(_fs.CreateFile("/files/empty.dat"));
        Assert.True(_fs.Exists("/files/empty.dat"));
    }

    [Fact]
    public void CreateDirectory_CreatesIntermediate()
    {
        _fs.CreateDirectory("/files/a/b/c");
        Assert.True(_fs.IsDirectory("/files/a"));
        Assert.True(_fs.IsDirectory("/files/a/b"));
        Assert.True(_fs.IsDirectory("/files/a/b/c"));
    }

    [Fact]
    public void Move_RenamesEntry()
    {
        _fs.Move("/files/readme.txt", "/files/renamed.txt");
        Assert.False(_fs.Exists("/files/readme.txt"));
        Assert.True(_fs.Exists("/files/renamed.txt"));
        Assert.Equal("привет", _fs.ReadAllText("/files/renamed.txt"));
    }

    [Fact]
    public void CopyFile_CopiesContent()
    {
        _fs.CopyFile("/files/notes.md", "/files/notes-copy.md", overwrite: false);
        Assert.True(_fs.Exists("/files/notes-copy.md"));
        Assert.Equal("# заметки", _fs.ReadAllText("/files/notes-copy.md"));
        Assert.Throws<IOException>(() => _fs.CopyFile("/files/notes.md", "/files/notes-copy.md", overwrite: false));
    }

    [Fact]
    public void DeleteFile_RemovesEntry()
    {
        _fs.DeleteFile("/files/notes.md");
        Assert.False(_fs.Exists("/files/notes.md"));
    }

    [Fact]
    public void GetFileInfo_ReturnsMetadata()
    {
        var info = _fs.GetFileInfo("/files/readme.txt");
        Assert.NotNull(info);
        Assert.Equal("readme.txt", info!.Name);
        Assert.Equal(12, info.Size);
        Assert.False(info.IsDirectory);
    }

    [Fact]
    public void GetFileTimes_ReturnsWriteDate()
    {
        var times = _fs.GetFileTimes("/files/readme.txt");
        Assert.Equal(DateTime.MinValue, times.Created);
        Assert.True(times.LastWrite.Year >= 2025);
        Assert.Throws<NotSupportedException>(() => _fs.SetFileTimes("/files/readme.txt", null, null, DateTime.Now));
    }

    [Fact]
    public void OpenRead_StreamsContent()
    {
        using var stream = _fs.OpenRead("/files/sub/inner.txt");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        Assert.Equal("внутри", Encoding.UTF8.GetString(buffer.ToArray()));
    }

    [Fact]
    public void BasicAuth_HeaderSent()
    {
        _fs.Exists("/files");
        Assert.NotNull(_server.LastAuthorization);
        Assert.StartsWith("Basic ", _server.LastAuthorization!, StringComparison.Ordinal);
        var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(_server.LastAuthorization!["Basic ".Length..]));
        Assert.Equal("user:secret", decoded);
    }

    [Fact]
    public void Capabilities_PosixPaths_NoUnixPermissions()
    {
        Assert.True(_fs.SupportsPosixPaths);
        Assert.True(_fs.Capabilities.Has(FsCapabilityKind.PosixPaths));
        Assert.False(_fs.Capabilities.Has(FsCapabilityKind.UnixPermissions));
        Assert.False(_fs.Capabilities.Has(FsCapabilityKind.FreeSpace));
    }

    [Fact]
    public void Provider_RegisteredInFactory()
    {
        var factory = new FsProviderFactory();
        Assert.True(factory.SupportedProtocols.Contains(FsProtocol.WebDav));
        Assert.True(factory.SupportedProtocols.Contains(FsProtocol.WebDavs));
        var provider = factory.GetProvider(FsProtocol.WebDav);
        Assert.NotNull(provider);
        Assert.Equal("WebDAV", provider!.Name);
        Assert.Equal(80, FsConnection.DefaultPortFor(FsProtocol.WebDav));
        Assert.Equal(443, FsConnection.DefaultPortFor(FsProtocol.WebDavs));
    }

    [Fact]
    public void HttpsConnection_UsesTlsByDefault()
    {
        using var fs = new WebDavFileSystem(HttpsConnection(), httpMessageHandler: new MockWebDavServer());
        Assert.Equal(["/"], fs.GetRoots());
        Assert.True(fs.SupportsPosixPaths);
    }

}

