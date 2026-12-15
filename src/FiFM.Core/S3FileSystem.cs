using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using FiFM.Core.Remote;

namespace FiFM.Core;

/// <summary>
/// Реализация <see cref="IFileSystem"/> поверх Amazon S3 и совместимых
/// объектных хранилищ (MinIO, Wasabi и т.п.): ListObjectsV2, GET, PUT, DELETE,
/// HEAD и серверное копирование (x-amz-copy-source). Запросы подписываются
/// AWS Signature Version 4 (HMAC-SHA256 без внешних зависимостей).
/// </summary>
/// <remarks>
/// Каталоги — «плоские»: каталог «/docs» отображается на объекты с префиксом
/// «docs/» (и, опционально, нулевой объект-маркер «docs/»). Имена ключей
/// трактуются как POSIX-пути относительно корня бакета.
/// </remarks>
public sealed class S3FileSystem : IFileSystem, IDisposable
{
    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly string _bucket;
    private readonly string _region;
    private readonly string _accessKey;
    private readonly string _secretKey;
    private readonly bool _ownsClient;
    private bool _disposed;

    /// <summary>Создаёт файловую систему S3 по параметрам подключения.</summary>
    /// <param name="connection">Параметры: Host — эндпоинт, User/Password — ключи
    /// доступа, Bucket — имя бакета, Region — регион, RemotePath — не используется
    /// (пути абсолютные внутри бакета).</param>
    /// <param name="httpMessageHandler">Обработчик транспорта; null — стандартный (в тестах подменяется).</param>
    public S3FileSystem(FsConnection connection, HttpMessageHandler? httpMessageHandler = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (string.IsNullOrEmpty(connection.Bucket))
            throw new ArgumentException("Для S3 необходимо указать Bucket.", nameof(connection));

        var scheme = connection.Port == 80 ? "http" : "https";
        _base = new Uri($"{scheme}://{connection.Host}/");
        _bucket = connection.Bucket.Trim('/');
        _region = string.IsNullOrEmpty(connection.Region) ? "us-east-1" : connection.Region;
        _accessKey = connection.User;
        _secretKey = connection.Password;

        _http = httpMessageHandler is null ? new HttpClient() : new HttpClient(httpMessageHandler, disposeHandler: true);
        _ownsClient = httpMessageHandler is null;
        _http.Timeout = TimeSpan.FromMinutes(5);
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => true;

    /// <inheritdoc/>
    /// <remarks>
    /// S3: POSIX-пути, перемещение и копирование поддерживаются; Unix-права,
    /// свободное место и надёжность транспорта объектное хранилище не даёт.
    /// </remarks>
    public FsCapabilities Capabilities =>
        FsCapabilities.Local(true)
            .Without(FsCapabilityKind.ReliableTransport | FsCapabilityKind.Attributes | FsCapabilityKind.FreeSpace | FsCapabilityKind.UnixPermissions);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => ["/"];

    // ==================== Подпись AWS SigV4 ====================

    private HttpRequestMessage SignedRequest(HttpMethod method, Uri uri, HttpContent? content = null,
        IDictionary<string, string>? extraHeaders = null)
    {
        var request = new HttpRequestMessage(method, uri);
        if (content is not null) request.Content = content;

        var body = content is null ? Array.Empty<byte>() : content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        var payloadHash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        var amzDate = now.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var dateStamp = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        request.Headers.TryAddWithoutValidation("x-amz-date", amzDate);
        request.Headers.TryAddWithoutValidation("x-amz-content-sha256", payloadHash);
        if (extraHeaders is not null)
            foreach (var (name, value) in extraHeaders)
                request.Headers.TryAddWithoutValidation(name, value);

        var host = uri.Authority;
        var headerValues = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["host"] = host,
            ["x-amz-content-sha256"] = payloadHash,
            ["x-amz-date"] = amzDate,
        };
        if (extraHeaders is not null)
            foreach (var (name, value) in extraHeaders)
                headerValues[name.ToLowerInvariant()] = value.Trim();

        var canonicalHeaders = string.Concat(headerValues.Select(kv => $"{kv.Key}:{kv.Value}\n"));
        var signedHeaders = string.Join(';', headerValues.Keys);
        var canonicalRequest = string.Join("\n",
            method.Method.ToUpperInvariant(),
            uri.AbsolutePath,
            CanonicalQuery(uri),
            canonicalHeaders,
            signedHeaders,
            payloadHash);

        var scope = $"{dateStamp}/{_region}/s3/aws4_request";
        var stringToSign = string.Join("\n",
            "AWS4-HMAC-SHA256",
            amzDate,
            scope,
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))).ToLowerInvariant());

        var signingKey = GetSigningKey(dateStamp);
        var signature = Convert.ToHexString(HMACSHA256.HashData(signingKey, Encoding.UTF8.GetBytes(stringToSign))).ToLowerInvariant();

        request.Headers.TryAddWithoutValidation("Authorization",
            $"AWS4-HMAC-SHA256 Credential={_accessKey}/{scope}, SignedHeaders={signedHeaders}, Signature={signature}");
        return request;
    }

    private byte[] GetSigningKey(string dateStamp)
    {
        var kDate = HMACSHA256.HashData(Encoding.UTF8.GetBytes("AWS4" + _secretKey), Encoding.UTF8.GetBytes(dateStamp));
        var kRegion = HMACSHA256.HashData(kDate, Encoding.UTF8.GetBytes(_region));
        var kService = HMACSHA256.HashData(kRegion, Encoding.UTF8.GetBytes("s3"));
        return HMACSHA256.HashData(kService, Encoding.UTF8.GetBytes("aws4_request"));
    }

    /// <summary>Канонический запрос: параметры отсортированы и закодированы.</summary>
    private static string CanonicalQuery(Uri uri)
    {
        var raw = uri.Query.TrimStart('?');
        if (raw.Length == 0) return string.Empty;
        return raw.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Select(parts => (Name: Uri.UnescapeDataString(parts[0]), Value: parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : string.Empty))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .ThenBy(p => p.Value, StringComparer.Ordinal)
            .Select(p => $"{Uri.EscapeDataString(p.Name)}={Uri.EscapeDataString(p.Value)}")
            .ToArray() is var parts2 && parts2.Length > 0 ? string.Join('&', parts2) : string.Empty;
    }

    private HttpRequestMessage SignedRequest(HttpMethod method, string key, HttpContent? content = null,
        IDictionary<string, string>? extraHeaders = null) =>
        SignedRequest(method, BuildUri(key), content, extraHeaders);

    // ==================== Проверка существования ====================

    /// <inheritdoc/>
    public bool Exists(string path) => TryHead(path) || IsDirectory(path);

    /// <inheritdoc/>
    public bool IsDirectory(string path)
    {
        // каталог — либо нулевой объект-маркер «path/», либо объекты с префиксом «path/»
        var marker = path.Trim('/') + "/";
        if (TryHead(marker)) return true;
        return HasObjectsWithPrefix(marker);
    }

    private bool TryHead(string path)
    {
        using var request = SignedRequest(HttpMethod.Head, path);
        try
        {
            using var response = _http.SendAsync(request).GetAwaiter().GetResult();
            return response.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    /// <summary>Есть ли объекты с заданным префиксом (кроме самого маркера).</summary>
    private bool HasObjectsWithPrefix(string prefix)
    {
        var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["list-type"] = "2",
            ["prefix"] = prefix,
            ["max-keys"] = "1",
        };
        using var request = SignedGetWithQuery(query);
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode) return false;
        var doc = XDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
        foreach (var item in doc.Root?.Elements(ns + "Contents") ?? [])
        {
            var key = item.Element(ns + "Key")?.Value ?? string.Empty;
            if (key != prefix) return true;
        }
        return false;
    }

    // ==================== Листинг ====================

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var prefix = path.Trim('/');
        var listPrefix = prefix.Length == 0 ? string.Empty : prefix + "/";
        var result = new List<FileEntry>();
        var directories = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var token = string.Empty;

        while (true)
        {
            var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["list-type"] = "2",
                ["delimiter"] = "/",
                ["prefix"] = listPrefix,
            };
            if (token.Length > 0) query["continuation-token"] = token;

            using var request = SignedGetWithQuery(query);
            using var response = _http.SendAsync(request).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                if (status == 404) break; // каталог не найден — пустой список
                throw new HttpRequestException($"S3: сервер вернул {status} при листинге «{path}».");
            }

            var xml = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var doc = XDocument.Parse(xml);
            var ns = doc.Root?.Name.Namespace ?? XNamespace.None;

            foreach (var cp in doc.Root?.Elements(ns + "CommonPrefixes") ?? [])
            {
                var cprefix = cp.Element(ns + "Prefix")?.Value ?? string.Empty;
                var name = cprefix.Trim('/').Split('/').Last();
                if (name.Length > 0 && !IsHidden(name, options)) directories.Add(name);
            }

            var contents = doc.Root?.Elements(ns + "Contents") ?? [];
            foreach (var item in contents)
            {
                var key = item.Element(ns + "Key")?.Value ?? string.Empty;
                if (key == listPrefix) continue; // сам объект-маркер каталога
                var rest = listPrefix.Length == 0 ? key : key[listPrefix.Length..];
                if (rest.Contains('/')) continue; // delimiters уже отсекли вложенность
                var name = rest.Split('/').Last();
                if (name.Length == 0 || IsHidden(name, options)) continue;
                if (options.FilterMask is not null && !MaskMatcher.Matches(options.FilterMask, name)) continue;

                var size = 0L;
                long.TryParse(item.Element(ns + "Size")?.Value, out size);
                var modified = DateTime.MinValue;
                if (DateTimeOffset.TryParse(item.Element(ns + "LastModified")?.Value,
                        CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.AssumeUniversal, out var dto))
                    modified = dto.LocalDateTime;

                result.Add(new FileEntry
                {
                    FullPath = Combine("/", Combine(listPrefix.TrimEnd('/'), name)),
                    Name = name,
                    IsDirectory = false,
                    Size = size,
                    Modified = modified,
                });
            }

            var truncated = string.Equals(doc.Root?.Element(ns + "IsTruncated")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var next = doc.Root?.Element(ns + "NextContinuationToken")?.Value;
            if (!truncated || string.IsNullOrEmpty(next)) break;
            token = next;
        }

        foreach (var dir in directories)
            result.Insert(0, new FileEntry
            {
                FullPath = Combine("/", Combine(listPrefix.TrimEnd('/'), dir)),
                Name = dir,
                IsDirectory = true,
                Size = 0,
            });

        return result;
    }

    /// <summary>GET-запрос с параметрами query (подпись по каноническому запросу).</summary>
    /// <summary>URL-путь ключа с кодированием сегментов (path-style: /bucket/key).</summary>
    private Uri BuildUri(string key)
    {
        var normalized = key.Trim('/');
        var urlPath = normalized.Length == 0
            ? _bucket
            : string.Join('/', normalized.Split('/').Select(s => Uri.EscapeDataString(s)));
        // завершающий слэш — маркер каталога (нулевой объект «dir/»)
        if (key.EndsWith('/', StringComparison.Ordinal) && normalized.Length > 0) urlPath += "/";
        return new Uri(_base, $"{_bucket}/{urlPath}".TrimStart('/'));
    }

    private HttpRequestMessage SignedGetWithQuery(SortedDictionary<string, string> query)
    {
        var qs = string.Join('&', query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        var uri = new Uri($"{_base}{_bucket}/?{qs}");
        return SignedRequest(HttpMethod.Get, uri);
    }

    private static bool IsHidden(string name, DirectoryListOptions options) =>
        name.StartsWith('.') && !options.ShowHidden;

    // ==================== Создание ====================

    /// <inheritdoc/>
    public void CreateDirectory(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var segment in segments)
        {
            current = Combine(current, segment);
            var marker = current.Trim('/') + "/";
            if (TryHead(marker)) continue;
            using var request = SignedRequest(HttpMethod.Put, marker, new ByteArrayContent([]));
            using var response = _http.SendAsync(request).GetAwaiter().GetResult();
            response.Dispose();
        }
    }

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        if (Exists(path)) return false;
        using var request = SignedRequest(HttpMethod.Put, path, new ByteArrayContent([]));
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        response.Dispose();
        return true;
    }

    // ==================== Перемещение и копирование ====================

    /// <inheritdoc/>
    public void Move(string source, string dest) => Move(source, dest, overwrite: false);

    /// <inheritdoc/>
    public void Move(string source, string dest, bool overwrite)
    {
        if (!overwrite && Exists(dest))
            throw new IOException($"Путь уже существует: {dest}");
        CopyObjectRaw(source, dest, overwrite);
        DeleteObjectRaw(source);
    }

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        if (!overwrite && Exists(destFile))
            throw new IOException($"Файл уже существует: {destFile}");
        CopyObjectRaw(sourceFile, destFile, overwrite);
    }

    private void CopyObjectRaw(string source, string dest, bool overwrite)
    {
        var sourceKey = $"/{_bucket}/{source.Trim('/')}";
        using var request = SignedRequest(HttpMethod.Put, dest, new ByteArrayContent([]),
            new Dictionary<string, string>
            {
                ["x-amz-copy-source"] = sourceKey,
            });
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw status switch
            {
                404 => new FileNotFoundException($"Объект не найден: {source}"),
                403 => new UnauthorizedAccessException($"Доступ запрещён: {source} → {dest}"),
                _ => new HttpRequestException($"S3: сервер вернул {status} при копировании «{source}»."),
            };
        }
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        CreateDirectory(destDir);
        foreach (var item in ListDirectory(sourceDir, new DirectoryListOptions(true)))
        {
            var dest = Combine(destDir, item.Name);
            if (item.IsDirectory) CopyDirectory(item.FullPath, dest, overwrite);
            else CopyFile(item.FullPath, dest, overwrite);
        }
    }

    // ==================== Удаление ====================

    /// <inheritdoc/>
    public void DeleteFile(string path) => DeleteObjectRaw(path);

    private void DeleteObjectRaw(string path)
    {
        using var request = SignedRequest(HttpMethod.Delete, path);
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        // S3 на несуществующий объект возвращает 204 — идемпотентно
        response.Dispose();
    }

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        var prefix = path.Trim('/') + "/";
        foreach (var objKey in ListAllKeys(prefix))
        {
            using var request = SignedRequest(HttpMethod.Delete, objKey);
            using var response = _http.SendAsync(request).GetAwaiter().GetResult();
            response.Dispose();
        }
        // маркер каталога (мог отсутствовать)
        if (TryHead(prefix)) DeleteObjectRaw(prefix);
    }

    /// <summary>Все ключи бакета с заданным префиксом (с пагинацией).</summary>
    private List<string> ListAllKeys(string prefix)
    {
        var keys = new List<string>();
        var token = string.Empty;
        while (true)
        {
            var query = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["list-type"] = "2",
                ["prefix"] = prefix,
            };
            if (token.Length > 0) query["continuation-token"] = token;
            using var request = SignedGetWithQuery(query);
            using var response = _http.SendAsync(request).GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode) break;

            var doc = XDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            var ns = doc.Root?.Name.Namespace ?? XNamespace.None;
            foreach (var item in doc.Root?.Elements(ns + "Contents") ?? [])
                keys.Add(item.Element(ns + "Key")?.Value ?? string.Empty);

            var truncated = string.Equals(doc.Root?.Element(ns + "IsTruncated")?.Value, "true", StringComparison.OrdinalIgnoreCase);
            var next = doc.Root?.Element(ns + "NextContinuationToken")?.Value;
            if (!truncated || string.IsNullOrEmpty(next)) break;
            token = next;
        }
        return keys;
    }

    // ==================== Свободное место ====================

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => 0; // S3 не предоставляет свободное место

    // ==================== Чтение и запись ====================

    /// <inheritdoc/>
    public string ReadAllText(string path) => Encoding.UTF8.GetString(ReadAllBytes(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path)
    {
        using var request = SignedRequest(HttpMethod.Get, path);
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw status == 404
                ? new FileNotFoundException($"Файл не найден: {path}", path)
                : new HttpRequestException($"S3: сервер вернул {status} при чтении «{path}».");
        }
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    /// <inheritdoc/>
    public Stream OpenRead(string path)
    {
        if (!Exists(path)) throw new FileNotFoundException($"Файл не найден: {path}", path);
        var request = SignedRequest(HttpMethod.Get, path);
        var response = _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw status == 404
                ? new FileNotFoundException($"Файл не найден: {path}", path)
                : new HttpRequestException($"S3: сервер вернул {status} при чтении «{path}».");
        }
        return new ResponseStream(response, response.Content.ReadAsStream());
    }

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        using var request = SignedRequest(HttpMethod.Put, path, new ByteArrayContent(data));
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw status == 404
                ? new FileNotFoundException($"Бакет или путь не найдены: {path}")
                : new HttpRequestException($"S3: сервер вернул {status} при записи «{path}».");
        }
    }

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) => WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

    // ==================== Даты и время ====================

    /// <inheritdoc/>
    /// <remarks>S3 отдаёт только дату записи (LastModified); создание и доступ — MinValue.</remarks>
    public FileTimes GetFileTimes(string path)
    {
        using var request = SignedRequest(HttpMethod.Head, path);
        using var response = _http.SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
            throw new FileNotFoundException($"Файл не найден: {path}", path);

        var write = DateTime.MinValue;
        string? raw = null;
        if (response.Headers.TryGetValues("Last-Modified", out var values))
            raw = values.FirstOrDefault();
        raw ??= response.Content?.Headers.LastModified?.ToString("R", CultureInfo.InvariantCulture);
        if (raw is not null && DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var modified))
            return new FileTimes(default, default, modified.UtcDateTime);
        return new FileTimes(DateTime.MinValue, DateTime.MinValue, write);
    }

    /// <inheritdoc/>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) =>
        throw new NotSupportedException("S3 не поддерживает установку дат и времени");

    // ==================== Вспомогательные ====================

    /// <summary>Соединяет каталог и имя в POSIX-путь.</summary>
    private static string Combine(string dir, string name) =>
        dir.EndsWith('/', StringComparison.Ordinal) || dir.Length == 0 ? dir + name : dir + "/" + name;

    /// <summary>Поток чтения, освобождающий и ответ, и поток вместе.</summary>
    private sealed class ResponseStream : Stream
    {
        private readonly HttpResponseMessage _response;
        private readonly Stream _inner;
        private bool _disposed;

        public ResponseStream(HttpResponseMessage response, Stream inner)
        {
            _response = response;
            _inner = inner;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override void Flush() => _inner.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _inner.Dispose();
                _response.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_ownsClient) _http.Dispose();
    }
}
