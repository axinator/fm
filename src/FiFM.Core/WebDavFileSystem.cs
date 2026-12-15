using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Xml.Linq;
using FiFM.Core.Remote;

namespace FiFM.Core;

/// <summary>
/// Реализация <see cref="IFileSystem"/> поверх WebDAV (RFC 2518/RFC 4918):
/// PROPFIND, GET, PUT, MKCOL, DELETE, MOVE, COPY поверх HttpClient.
/// Пути трактуются как POSIX-пути сервера (корень «/»).
/// </summary>
public sealed class WebDavFileSystem : IFileSystem, IDisposable
{
    private static readonly XNamespace Dav = "DAV:";

    private readonly HttpClient _http;
    private readonly Uri _base;
    private readonly string _basePath; // URL-путь базового каталога, всегда с «/» в конце
    private readonly bool _ownsClient;
    private bool _disposed;

    /// <summary>Создаёт файловую систему WebDAV по параметрам подключения.</summary>
    /// <param name="connection">Параметры (Host, User/Password — Basic, RemotePath — базовый каталог).</param>
    /// <param name="httpMessageHandler">Обработчик транспорта; null — стандартный (для тестов подменяется).</param>
    /// <param name="httpClient">Готовый HttpClient; null — создаётся внутри (для тестов подменяется).</param>
    public WebDavFileSystem(FsConnection connection, HttpMessageHandler? httpMessageHandler = null, HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(connection);

        var scheme = connection.Protocol == FsProtocol.WebDavs ? "https" : "http";
        var authority = connection.Port > 0 && connection.Port != DefaultPortForProtocol(connection.Protocol)
            ? $"{connection.Host}:{connection.Port}"
            : connection.Host;
        _base = new Uri($"{scheme}://{authority}/");

        _basePath = NormalizeBasePath(connection.RemotePath);

        _http = httpClient ?? CreateClient(httpMessageHandler);
        _ownsClient = httpClient is null;

        if (!string.IsNullOrEmpty(connection.User) && connection.User != "anonymous")
        {
            var credentials = Convert.ToBase64String(
                Encoding.UTF8.GetBytes($"{connection.User}:{connection.Password}"));
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", credentials);
        }
    }

    private static int DefaultPortForProtocol(FsProtocol protocol) => FsConnection.DefaultPortFor(protocol);

    private static HttpClient CreateClient(HttpMessageHandler? handler)
    {
        var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: true);
        client.Timeout = TimeSpan.FromMinutes(5);
        return client;
    }

    /// <summary>URL-путь RemotePath с завершающим «/» (percent-encoding сохранён).</summary>
    private static string NormalizeBasePath(string remotePath)
    {
        var path = string.IsNullOrEmpty(remotePath) || remotePath == "/" ? "/" : remotePath;
        if (!path.StartsWith('/', StringComparison.Ordinal)) path = "/" + path;
        if (!path.EndsWith('/', StringComparison.Ordinal)) path += "/";
        return path;
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => true;

    /// <inheritdoc/>
    /// <remarks>
    /// WebDAV: POSIX-пути, перемещение, создание/удаление; Unix-права и
    /// свободное место сервер, как правило, не отдаёт.
    /// </remarks>
    public FsCapabilities Capabilities =>
        FsCapabilities.Local(true)
            .Without(FsCapabilityKind.ReliableTransport | FsCapabilityKind.Attributes | FsCapabilityKind.FreeSpace | FsCapabilityKind.UnixPermissions);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => ["/"];

    // ==================== Базовые запросы ====================

    /// <summary>Собирает абсолютный URI из серверного POSIX-пути.</summary>
    private Uri BuildUri(string path)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var urlPath = string.Concat(segments.Select(s => Uri.EscapeDataString(s) + "/"));
        return new Uri(_base, _basePath + urlPath);
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, HttpContent? content = null)
    {
        var request = new HttpRequestMessage(method, BuildUri(path));
        if (content is not null) request.Content = content;
        return request;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
    {
        var response = await _http.SendAsync(request).ConfigureAwait(false);
        return response;
    }

    /// <summary>Бросает понятное исключение по коду ответа (404 → FileNotFoundException).</summary>
    private static void EnsureSuccess(HttpResponseMessage response, string path)
    {
        if (response.IsSuccessStatusCode) return;
        var status = (int)response.StatusCode;
        response.Dispose();
        throw status switch
        {
            404 => new FileNotFoundException($"Путь не найден: {path}"),
            409 => new InvalidOperationException($"Конфликт состояния WebDAV при операции с «{path}»."),
            412 => new InvalidOperationException($"Условие Preconditionfailed при операции с «{path}»."),
            405 => new InvalidOperationException($"Сервер не поддерживает операцию над «{path}»."),
            507 => new InvalidOperationException($"Недостаточно места на сервере для «{path}»."),
            _ => new HttpRequestException($"WebDAV: сервер вернул {status} при работе с «{path}»."),
        };
    }

    // ==================== Проверка существования ====================

    /// <inheritdoc/>
    public bool Exists(string path)
    {
        using var request = CreateRequest(new HttpMethod("PROPFIND"), path);
        request.Headers.TryAddWithoutValidation("Depth", "0");
        request.Content = new StringContent(PropfindBody(), Encoding.UTF8, "application/xml");
        using var response = SendAsync(request).GetAwaiter().GetResult();
        return response.IsSuccessStatusCode;
    }

    /// <inheritdoc/>
    public bool IsDirectory(string path)
    {
        using var request = CreateRequest(new HttpMethod("PROPFIND"), path);
        request.Headers.TryAddWithoutValidation("Depth", "0");
        request.Content = new StringContent(PropfindBody(), Encoding.UTF8, "application/xml");
        using var response = SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode) return false;

        var doc = XDocument.Parse(response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
        return doc.Descendants(Dav + "response")
            .Select(r => r.Element(Dav + "propstat")?.Element(Dav + "prop")
                ?.Element(Dav + "resourcetype")?.Element(Dav + "collection"))
            .Any(c => c is not null);
    }

    private static string PropfindBody() =>
        "<?xml version=\"1.0\" encoding=\"utf-8\"?>" +
        "<d:propfind xmlns:d=\"DAV:\"><d:prop>" +
        "<d:resourcetype/><d:getcontentlength/><d:getlastmodified/><d:displayname/>" +
        "</d:prop></d:propfind>";

    // ==================== Листинг ====================

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        using var request = CreateRequest(new HttpMethod("PROPFIND"), path);
        request.Headers.TryAddWithoutValidation("Depth", "1");
        request.Content = new StringContent(PropfindBody(), Encoding.UTF8, "application/xml");

        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, path);

        var result = new List<FileEntry>();
        var xml = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        var doc = XDocument.Parse(xml);

        foreach (var item in doc.Descendants(Dav + "response"))
        {
            var href = item.Element(Dav + "href")?.Value;
            if (href is null) continue;

            var decoded = Uri.UnescapeDataString(href.TrimStart('/'));
            // Пропускаем сам запрошенный каталог (его href совпадает с путём запроса)
            if (string.Equals(decoded.Trim('/'), path.Trim('/'), StringComparison.OrdinalIgnoreCase)) continue;

            var prop = item.Element(Dav + "propstat")?.Element(Dav + "prop");
            var isDir = prop?.Element(Dav + "resourcetype")?.Element(Dav + "collection") is not null;
            var name = prop?.Element(Dav + "displayname")?.Value;
            if (string.IsNullOrEmpty(name))
            {
                // displayname может отсутствовать — берём последний сегмент href
                var trimmed = decoded.Trim('/');
                name = trimmed.Length == 0
                    ? decoded
                    : trimmed[(trimmed.LastIndexOf('/') + 1)..];
            }
            if (name is "." or "..") continue;
            if (name.Length == 0) continue;

            if (!options.ShowHidden && name.StartsWith('.', StringComparison.Ordinal)) continue;
            if (options.FilterMask is { } mask && mask != "*" && !MaskMatcher.Matches(mask, name)) continue;

            var size = 0L;
            var lengthText = prop?.Element(Dav + "getcontentlength")?.Value;
            if (!isDir && lengthText is not null) long.TryParse(lengthText, out size);

            var modified = DateTime.MinValue;
            var modifiedText = prop?.Element(Dav + "getlastmodified")?.Value;
            if (modifiedText is not null &&
                DateTimeOffset.TryParse(modifiedText, CultureInfo.GetCultureInfo("en-US"),
                    DateTimeStyles.AllowLeadingWhite | DateTimeStyles.AllowTrailingWhite, out var dto))
                modified = dto.LocalDateTime;

            result.Add(new FileEntry
            {
                FullPath = Combine(path, name),
                Name = name,
                IsDirectory = isDir,
                Size = size,
                Modified = modified,
            });
        }

        return result
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc/>
    public FileEntry? GetFileInfo(string path)
    {
        // отдельный PROPFIND Depth:0 — точнее и дешевле листинга родителя
        var name = NameOf(path);
        if (name.Length == 0) return null;

        using var request = CreateRequest(new HttpMethod("PROPFIND"), path);
        request.Headers.TryAddWithoutValidation("Depth", "0");
        request.Content = new StringContent(PropfindBody(), Encoding.UTF8, "application/xml");
        using var response = SendAsync(request).GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode) return null;

        var xml = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
        var doc = XDocument.Parse(xml);
        var item = doc.Descendants(Dav + "response").FirstOrDefault();
        if (item is null) return null;

        var prop = item.Element(Dav + "propstat")?.Element(Dav + "prop");
        var isDir = prop?.Element(Dav + "resourcetype")?.Element(Dav + "collection") is not null;
        var size = 0L;
        if (!isDir && long.TryParse(prop?.Element(Dav + "getcontentlength")?.Value, out var len)) size = len;

        var modified = DateTime.MinValue;
        if (DateTimeOffset.TryParse(prop?.Element(Dav + "getlastmodified")?.Value,
                CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.AllowLeadingWhite, out var dto))
            modified = dto.LocalDateTime;

        return new FileEntry
        {
            FullPath = path,
            Name = name,
            IsDirectory = isDir,
            Size = size,
            Modified = modified,
        };
    }

    // ==================== Создание ====================

    /// <inheritdoc/>
    public void CreateDirectory(string path)
    {
        // MKCOL создаёт только один каталог; промежуточные создаём по цепочке
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = string.Empty;
        foreach (var segment in segments)
        {
            current = Combine(current.Length == 0 ? "/" : current, segment);
            if (Exists(current)) continue;
            using var request = CreateRequest(new HttpMethod("MKCOL"), current);
            using var response = SendAsync(request).GetAwaiter().GetResult();
            // 405 — каталог уже существует (создан параллельно или сервер разрешил)
            if (!response.IsSuccessStatusCode && response.StatusCode != HttpStatusCode.MethodNotAllowed)
                EnsureSuccess(response, current);
            response.Dispose();
        }
    }

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        if (Exists(path)) return false;
        using var request = CreateRequest(HttpMethod.Put, path, new ByteArrayContent([]));
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, path);
        return true;
    }

    // ==================== Перемещение и копирование ====================

    /// <inheritdoc/>
    public void Move(string source, string dest) => Move(source, dest, overwrite: false);

    /// <inheritdoc/>
    public void Move(string source, string dest, bool overwrite)
    {
        using var request = CreateRequest(new HttpMethod("MOVE"), source);
        request.Headers.TryAddWithoutValidation("Destination", BuildUri(dest).ToString());
        request.Headers.TryAddWithoutValidation("Depth", "infinity");
        request.Headers.TryAddWithoutValidation("Overwrite", overwrite ? "T" : "F");
        using var response = SendAsync(request).GetAwaiter().GetResult();
        if (response.StatusCode == HttpStatusCode.Created || response.StatusCode == HttpStatusCode.NoContent ||
            response.StatusCode == HttpStatusCode.Accepted || response.StatusCode == HttpStatusCode.OK)
        {
            response.Dispose();
            return;
        }
        EnsureSuccess(response, source);
    }

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        if (!overwrite && Exists(destFile))
            throw new IOException($"Файл уже существует: {destFile}");

        using var request = CreateRequest(new HttpMethod("COPY"), sourceFile);
        request.Headers.TryAddWithoutValidation("Destination", BuildUri(destFile).ToString());
        request.Headers.TryAddWithoutValidation("Overwrite", overwrite ? "T" : "F");
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, sourceFile);
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        // серверный COPY с Depth:infinity — без рекурсии на стороне клиента
        if (!overwrite && Exists(destDir))
            throw new IOException($"Каталог уже существует: {destDir}");

        if (!Exists(destDir)) CreateDirectory(destDir);
        using var request = CreateRequest(new HttpMethod("COPY"), sourceDir);
        request.Headers.TryAddWithoutValidation("Destination", BuildUri(CombineUrlPath(destDir, NameOf(sourceDir))).ToString());
        request.Headers.TryAddWithoutValidation("Depth", "infinity");
        request.Headers.TryAddWithoutValidation("Overwrite", overwrite ? "T" : "F");
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, sourceDir);
    }

    // ==================== Удаление ====================

    /// <inheritdoc/>
    public void DeleteFile(string path)
    {
        using var request = CreateRequest(HttpMethod.Delete, path);
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, path);
    }

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        // сначала содержимое (не все серверы удаляют коллекции рекурсивно), затем саму коллекцию
        foreach (var item in ListDirectory(path, new DirectoryListOptions()))
            if (item.IsDirectory) DeleteDirectory(item.FullPath);
            else DeleteFile(item.FullPath);

        using var request = CreateRequest(HttpMethod.Delete, path);
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, path);
    }

    // ==================== Свободное место ====================

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => 0; // WebDAV не предоставляет свободное место

    // ==================== Чтение и запись ====================

    /// <inheritdoc/>
    public string ReadAllText(string path) =>
        Encoding.UTF8.GetString(ReadAllBytes(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path)
    {
        using var request = CreateRequest(HttpMethod.Get, path);
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, path);
        return response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
    }

    /// <inheritdoc/>
    public Stream OpenRead(string path)
    {
        if (!Exists(path)) throw new FileNotFoundException($"Файл не найден: {path}", path);
        var request = CreateRequest(HttpMethod.Get, path);
        var response = _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead)
            .GetAwaiter().GetResult();
        if (!response.IsSuccessStatusCode)
        {
            var status = (int)response.StatusCode;
            response.Dispose();
            throw status == 404
                ? new FileNotFoundException($"Файл не найден: {path}", path)
                : new HttpRequestException($"WebDAV: сервер вернул {status} при чтении «{path}».");
        }
        return new ResponseStream(response, response.Content.ReadAsStream());
    }

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        using var request = CreateRequest(HttpMethod.Put, path, new ByteArrayContent(data));
        using var response = SendAsync(request).GetAwaiter().GetResult();
        EnsureSuccess(response, path);
    }

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) =>
        WriteAllBytes(path, Encoding.UTF8.GetBytes(text));

    // ==================== Даты и время (META-01) ====================

    /// <inheritdoc/>
    /// <remarks>
    /// WebDAV отдаёт только дату записи (getlastmodified); создание и доступ —
    /// MinValue (протокол не хранит).
    /// </remarks>
    public FileTimes GetFileTimes(string path)
    {
        var info = GetFileInfo(path) ?? throw new FileNotFoundException($"Файл не найден: {path}", path);
        var write = info.Modified;
        return new FileTimes(DateTime.MinValue, DateTime.MinValue, write);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Стандарт WebDAV (RFC 4918) не определяет способ установки даты записи;
    /// расширения серверов (setlastmodified) не поддерживаются намеренно.
    /// </remarks>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) =>
        throw new NotSupportedException("WebDAV не поддерживает установку дат и времени");

    // ==================== Вспомогательные ====================

    /// <summary>Имя элемента из хвоста пути.</summary>
    private static string NameOf(string path)
    {
        var trimmed = path.Trim('/');
        return trimmed.Length == 0 ? string.Empty : trimmed[(trimmed.LastIndexOf('/') + 1)..];
    }

    /// <summary>Соединяет каталог и имя в POSIX-путь.</summary>
    private static string Combine(string dir, string name) =>
        dir.EndsWith('/', StringComparison.Ordinal) ? dir + name : dir + "/" + name;

    /// <summary>URL-путь без имени (для Destination при копировании каталога).</summary>
    private static string CombineUrlPath(string destDir, string name) =>
        destDir.TrimEnd('/') + "/" + name;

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