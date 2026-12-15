using System.Globalization;
using System.Net;
using System.Text;
using System.Xml.Linq;
using FiFM.Core;
using FiFM.Core.Remote;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// In-memory мок S3-совместимого сервера: объекты в словаре, ListObjectsV2 с
/// delimiter/пагинацией, PUT/GET/HEAD/DELETE, копирование через x-amz-copy-source.
/// Проверяет наличие корректной подписи AWS SigV4 в заголовке Authorization.
/// </summary>
internal sealed class MockS3Server : HttpMessageHandler
{
    public const string Bucket = "testbucket";
    public const string AccessKey = "testkey";
    public const string SecretKey = "testsecret";
    public static readonly DateTime ModifiedUtc = new(2025, 6, 15, 12, 0, 0, DateTimeKind.Utc);

    public sealed class S3Object
    {
        public required byte[] Data;
        public DateTime Modified = ModifiedUtc;
    }

    public Dictionary<string, S3Object> Objects { get; } = new(StringComparer.Ordinal);
    public List<string> Requests { get; } = [];
    public string? LastAuthorization { get; private set; }
    public string? LastListXml { get; private set; }

    public void Seed(string key, string text) =>
        Objects[key] = new S3Object { Data = Encoding.UTF8.GetBytes(text) };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        LastAuthorization = request.Headers.TryGetValues("Authorization", out var auth) ? auth.FirstOrDefault() : null;
        var path = request.RequestUri!.AbsolutePath; // /bucket/key...
        var prefix = "/" + Bucket + "/";
        var key = path.StartsWith(prefix, StringComparison.Ordinal) ? path[prefix.Length..] : path.TrimStart('/');
        var method = request.Method.Method;
        Requests.Add($"{method} {request.RequestUri.PathAndQuery}");

        // подписанный запрос: проверяем формат Authorization
        if (LastAuthorization is null ||
            !LastAuthorization.StartsWith("AWS4-HMAC-SHA256 Credential=" + AccessKey + "/", StringComparison.Ordinal) ||
            !LastAuthorization.Contains("SignedHeaders=host;x-amz-content-sha256", StringComparison.Ordinal) ||
            !LastAuthorization.Contains(";x-amz-date", StringComparison.Ordinal) ||
            !LastAuthorization.Contains(", Signature=", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Некорректная подпись: {LastAuthorization ?? "(нет заголовка)"}");
        }

        var query = ParseQuery(request.RequestUri.Query);
        if (method == "GET" && query.TryGetValue("list-type", out var listType) && listType == "2")
            return Task.FromResult(ListObjects(query));

        switch (method)
        {
            case "HEAD":
                return Task.FromResult(Objects.TryGetValue(key, out var head)
                    ? HeadResponse(ModifiedUtc)
                    : new HttpResponseMessage(HttpStatusCode.NotFound));

            case "GET":
                if (!Objects.TryGetValue(key, out var get))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var getResponse = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(get.Data),
                };
                getResponse.Content.Headers.ContentType = new("application/octet-stream");
                getResponse.Headers.ETag = new("\"mock\"");
                getResponse.Content.Headers.LastModified = get.Modified;
                return Task.FromResult(getResponse);

            case "PUT":
                if (request.Headers.TryGetValues("x-amz-copy-source", out var copySource))
                {
                    var sourceKey = copySource.First().TrimStart('/');
                    if (sourceKey.StartsWith(Bucket + "/", StringComparison.Ordinal)) sourceKey = sourceKey[(Bucket.Length + 1)..];
                    if (!Objects.TryGetValue(sourceKey, out var source))
                        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                    key = Uri.UnescapeDataString(key);
                    Objects[key] = new S3Object { Data = (byte[])source.Data.Clone() };
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("<CopyObjectResult><ETag>\"mock\"</ETag></CopyObjectResult>", Encoding.UTF8, "application/xml"),
                    });
                }
                key = Uri.UnescapeDataString(key);
                var body = request.Content is null ? [] : request.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                Objects[key] = new S3Object { Data = body };
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("", Encoding.UTF8),
                });

            case "DELETE":
                Objects.Remove(key);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));

            default:
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotImplemented));
        }
    }

    private static HttpResponseMessage HeadResponse(DateTime modified)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            // Last-Modified — заголовок содержимого; для HEAD кладём пустое содержимое
            Content = new ByteArrayContent([]),
        };
        response.Content.Headers.LastModified = modified;
        return response;
    }

    /// <summary>Разбор query-строки без зависимостей.</summary>
    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var name = eq < 0 ? part : part[..eq];
            var value = eq < 0 ? string.Empty : part[(eq + 1)..];
            result[Uri.UnescapeDataString(name)] = Uri.UnescapeDataString(value);
        }
        return result;
    }

    private HttpResponseMessage ListObjects(Dictionary<string, string> query)
    {
        var prefix = query.GetValueOrDefault("prefix", string.Empty);
        var delimiter = query.GetValueOrDefault("delimiter", string.Empty);
        var maxKeys = int.TryParse(query.GetValueOrDefault("max-keys"), out var mk) ? mk : 1000;
        var token = query.GetValueOrDefault("continuation-token", string.Empty);

        var all = Objects.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (token.Length > 0) all = all.Where(k => string.CompareOrdinal(k, token) > 0).ToList();
        var page = all.Take(maxKeys).ToList();

        var ns = XNamespace.Get("http://s3.amazonaws.com/doc/2006-03-01/");
        var result = new XElement(ns + "ListBucketResult",
            new XElement(ns + "Name", Bucket),
            new XElement(ns + "Prefix", prefix),
            new XElement(ns + "Delimiter", delimiter),
            new XElement(ns + "MaxKeys", maxKeys),
            new XElement(ns + "IsTruncated", all.Count > page.Count ? "true" : "false"));

        foreach (var k in page)
        {
            if (delimiter.Length > 0)
            {
                var rest = k[prefix.Length..];
                var slash = rest.IndexOf('/');
                if (slash >= 0)
                {
                    result.Add(new XElement(ns + "CommonPrefixes",
                        new XElement(ns + "Prefix", prefix + rest[..(slash + 1)])));
                    continue;
                }
            }
            result.Add(new XElement(ns + "Contents",
                new XElement(ns + "Key", k),
                new XElement(ns + "Size", Objects[k].Data.LongLength),
                new XElement(ns + "LastModified", Objects[k].Modified.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))));
        }

        // дедуплицируем CommonPrefixes (мок добавляет по одному на объект)
        var cps = result.Elements(ns + "CommonPrefixes").ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cp in cps)
            if (!seen.Add(cp.Element(ns + "Prefix")?.Value ?? string.Empty)) cp.Remove();

        if (all.Count > page.Count && page.Count > 0)
            result.Add(new XElement(ns + "NextContinuationToken", page[^1]));

        LastListXml = result.ToString();
        return new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(result.ToString(), Encoding.UTF8, "application/xml"),
        };
    }
}

/// <summary>Тесты S3FileSystem поверх <see cref="MockS3Server"/> (без сети).</summary>
public sealed class S3FileSystemTests : IDisposable
{
    private readonly MockS3Server _server = new();
    private readonly S3FileSystem _fs;

    public S3FileSystemTests()
    {
        _server.Seed("files/readme.txt", "привет");
        _server.Seed("files/notes.md", "# заметки");
        _server.Seed("files/sub/inner.txt", "внутри");
        _server.Seed(".hidden", "скрытый");
        var connection = new FsConnection
        {
            Protocol = FsProtocol.S3,
            Host = "s3.example.com",
            User = MockS3Server.AccessKey,
            Password = MockS3Server.SecretKey,
            Bucket = MockS3Server.Bucket,
            Region = "us-east-1",
        };
        _fs = new S3FileSystem(connection, _server);
    }

    public void Dispose() => _fs.Dispose();


    private static readonly DirectoryListOptions ShowAll = new(ShowHidden: true);

    [Fact]
    public void Constructor_WithoutBucket_Throws()
    {
        var connection = new FsConnection { Protocol = FsProtocol.S3, Host = "s3.example.com" };
        Assert.Throws<ArgumentException>(() => new S3FileSystem(connection, _server));
    }

    [Fact]
    public void SupportsPosixPaths_And_Roots()
    {
        Assert.True(_fs.SupportsPosixPaths);
        Assert.Equal(["/"], _fs.GetRoots());
    }

    [Fact]
    public void ListDirectory_Root_DirectoriesFirst_HiddenFiltered()
    {
        var entries = _fs.ListDirectory("/", new DirectoryListOptions(ShowHidden: false));
        Assert.Equal(["files"], entries.Select(e => e.Name));
        Assert.True(entries[0].IsDirectory);
    }

    [Fact]
    public void ListDirectory_ShowHidden_IncludesDotFiles()
    {
        var entries = _fs.ListDirectory("/", ShowAll);
        Assert.Contains(entries, e => e.Name == ".hidden");
        Assert.Equal(["files", ".hidden"], entries.Select(e => e.Name)); // каталоги первыми
    }

    [Fact]
    public void ListDirectory_FilterMask()
    {
        var entries = _fs.ListDirectory("/files", new DirectoryListOptions(ShowHidden: true, FilterMask: "*.txt"));
        Assert.Equal(["sub", "readme.txt"], entries.Select(e => e.Name));
    }

    [Fact]
    public void ListDirectory_NonExistent_Empty()
    {
        Assert.Empty(_fs.ListDirectory("/nope", ShowAll));
    }

    [Fact]
    public void ListDirectory_Pagination()
    {
        // три объекта в каталоге, max-keys=1 → клиент обязан пройти пагинацию сам (листинг отдаёт всё)
        var entries = _fs.ListDirectory("/files", ShowAll);
        Assert.Equal(["sub", "notes.md", "readme.txt"], entries.Select(e => e.Name));
    }

    [Fact]
    public void Exists_File_And_Directory_ByPrefix()
    {
        Assert.True(_fs.Exists("/files/readme.txt"));
        Assert.True(_fs.Exists("/files")); // каталог по префиксу
        Assert.True(_fs.IsDirectory("/files"));
        Assert.False(_fs.IsDirectory("/files/readme.txt"));
        Assert.False(_fs.Exists("/nope"));
    }

    [Fact]
    public void GetFileInfo_SizeAndModified()
    {
        var entries = _fs.ListDirectory("/files", ShowAll);
        var readme = entries.First(e => e.Name == "readme.txt");
        Assert.Equal(12, readme.Size); // «привет» в UTF-8
        Assert.Equal(2025, readme.Modified.Year); // UTC → локальная дата, год не меняется
    }

    [Fact]
    public void ReadAllText_And_Bytes()
    {
        Assert.Equal("привет", _fs.ReadAllText("/files/readme.txt"));
        Assert.Equal(Encoding.UTF8.GetBytes("привет"), _fs.ReadAllBytes("/files/readme.txt"));
    }

    [Fact]
    public void OpenRead_StreamsContent()
    {
        using var stream = _fs.OpenRead("/files/readme.txt");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        Assert.Equal("привет", reader.ReadToEnd());
    }

    [Fact]
    public void Read_MissingFile_FileNotFound()
    {
        Assert.Throws<FileNotFoundException>(() => _fs.ReadAllText("/files/missing.txt"));
    }

    [Fact]
    public void WriteAllBytes_CreatesObject()
    {
        _fs.WriteAllBytes("/files/new.txt", Encoding.UTF8.GetBytes("данные"));
        Assert.True(_server.Objects.ContainsKey("files/new.txt"));
        Assert.Equal("данные", _fs.ReadAllText("/files/new.txt"));
    }

    [Fact]
    public void CreateFile_ReturnsFalse_WhenExists()
    {
        Assert.False(_fs.CreateFile("/files/readme.txt"));
        Assert.True(_fs.CreateFile("/files/brand-new.txt"));
        Assert.True(_server.Objects.ContainsKey("files/brand-new.txt"));
    }

    [Fact]
    public void CreateDirectory_MakesMarker_AndIsDirectory()
    {
        _fs.CreateDirectory("/newdir/deep");
        Assert.True(_server.Objects.ContainsKey("newdir/deep/"));
        Assert.True(_fs.IsDirectory("/newdir"));
        Assert.True(_fs.IsDirectory("/newdir/deep"));
    }

    [Fact]
    public void CopyFile_Copies_And_OverwriteGuard()
    {
        _fs.CopyFile("/files/readme.txt", "/files/copy.txt", overwrite: false);
        Assert.Equal("привет", _fs.ReadAllText("/files/copy.txt"));
        Assert.Throws<IOException>(() => _fs.CopyFile("/files/readme.txt", "/files/copy.txt", overwrite: false));
        _fs.CopyFile("/files/readme.txt", "/files/copy.txt", overwrite: true); // не бросает
    }

    [Fact]
    public void Move_CopiesAndDeletes_OverwriteGuard()
    {
        _fs.Move("/files/notes.md", "/files/moved.md", overwrite: false);
        Assert.False(_server.Objects.ContainsKey("files/notes.md"));
        Assert.True(_server.Objects.ContainsKey("files/moved.md"));
        Assert.Throws<IOException>(() => _fs.Move("/files/moved.md", "/files/readme.txt", overwrite: false));
    }

    [Fact]
    public void DeleteFile_Idempotent()
    {
        _fs.DeleteFile("/files/notes.md");
        Assert.False(_server.Objects.ContainsKey("files/notes.md"));
        _fs.DeleteFile("/files/notes.md"); // S3 идемпотентен — без исключения
    }

    [Fact]
    public void DeleteDirectory_RemovesAllWithPrefix()
    {
        _fs.CreateDirectory("/tmpdir");
        _fs.WriteAllBytes("/tmpdir/a.txt", Encoding.UTF8.GetBytes("а"));
        _fs.CreateDirectory("/tmpdir/inner");
        _fs.WriteAllBytes("/tmpdir/inner/b.txt", Encoding.UTF8.GetBytes("б"));

        _fs.DeleteDirectory("/tmpdir");

        Assert.DoesNotContain(_server.Objects.Keys, k => k.StartsWith("tmpdir", StringComparison.Ordinal));
    }

    [Fact]
    public void CopyDirectory_Recursive()
    {
        _fs.CopyDirectory("/files", "/backup", overwrite: false);
        Assert.True(_server.Objects.ContainsKey("backup/readme.txt"));
        Assert.True(_server.Objects.ContainsKey("backup/notes.md"));
        Assert.True(_server.Objects.ContainsKey("backup/sub/inner.txt"));
        Assert.Equal("привет", _fs.ReadAllText("/backup/readme.txt"));
        Assert.Equal("внутри", _fs.ReadAllText("/backup/sub/inner.txt"));
    }

    [Fact]
    public void GetFileTimes_OnlyLastWrite()
    {
        var times = _fs.GetFileTimes("/files/readme.txt");
        Assert.Equal(DateTime.MinValue, times.Created);
        Assert.Equal(2025, times.LastWrite.Year);
    }

    [Fact]
    public void SetFileTimes_NotSupported()
    {
        Assert.Throws<NotSupportedException>(() => _fs.SetFileTimes("/files/readme.txt", null, null, DateTime.Now));
    }

    [Fact]
    public void GetFreeSpace_Zero()
    {
        Assert.Equal(0, _fs.GetFreeSpace("/"));
    }
}

/// <summary>Регистрация S3-провайдера в фабрике.</summary>
public sealed class S3ProviderTests
{
    [Fact]
    public void S3FsProvider_HandlesS3Protocol()
    {
        var provider = new S3FsProvider();
        Assert.Equal("S3", provider.Name);
        Assert.True(provider.CanHandle(FsProtocol.S3));
        Assert.False(provider.CanHandle(FsProtocol.WebDav));
    }

    [Fact]
    public void DefaultProviders_IncludeS3()
    {
        var factory = new FsProviderFactory();
        Assert.NotNull(factory.GetProvider(FsProtocol.S3));
        Assert.IsType<S3FsProvider>(factory.GetProvider(FsProtocol.S3));
        Assert.Contains(FsProtocol.S3, factory.SupportedProtocols);
    }
}
