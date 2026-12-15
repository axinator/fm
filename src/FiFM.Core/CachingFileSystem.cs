namespace FiFM.Core;

/// <summary>
/// VFS-05: кэш метаданных — декоратор над <see cref="IFileSystem"/>.
/// Кэширует снимки метаданных (GetFileInfo/Exists/IsDirectory) и результаты
/// перечисления каталогов (ListDirectory) с временем жизни TTL.
/// Любая мутирующая операция через декоратор (запись, удаление, перемещение,
/// копирование, создание, установка атрибутов/дат) инвалидирует кэш затронутого
/// пути и всех его предков (включая списки содержимого родительских каталогов).
/// Операции чтения данных (ReadAllText/ReadAllBytes/OpenRead/GetFreeSpace)
/// не кэшируются — данные всегда свежи.
/// </summary>
public sealed class CachingFileSystem : IFileSystem
{
    /// <summary>Классический TTL записи кэша (мс).</summary>
    public const int DefaultTtlMs = 5000;

    private static readonly char[] Separators = ['/', '\\'];

    private readonly IFileSystem _inner;
    private readonly long _ttlMs;
    private readonly object _gate = new();

    // Кэши по типам данных. Ключ — путь (или каталог+опции для списков).
    private readonly Dictionary<string, Timed<FileEntry?>> _info = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Timed<bool>> _exists = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Timed<bool>> _isDir = new(StringComparer.Ordinal);
    private readonly Dictionary<DirListKey, Timed<IReadOnlyList<FileEntry>>> _lists = new();
    private Timed<IReadOnlyList<string>>? _roots;

    private long _hits;
    private long _misses;
    private long _invalidations;

    /// <summary>Создаёт декоратор кэша над внутренней ФС.</summary>
    /// <param name="inner">Реальная ФС (провайдер).</param>
    /// <param name="ttlMs">Время жизни записи кэша в миллисекундах.</param>
    public CachingFileSystem(IFileSystem inner, int ttlMs = DefaultTtlMs)
    {
        if (ttlMs <= 0) throw new ArgumentOutOfRangeException(nameof(ttlMs), "TTL должен быть положительным");
        _inner = inner;
        _ttlMs = ttlMs;
    }

    /// <summary>Внутренняя ФС (для диагностики и обхода кэша).</summary>
    public IFileSystem Inner => _inner;

    /// <summary>Попаданий в кэш (счётчик для тестов и диагностики).</summary>
    public long CacheHits => Interlocked.Read(ref _hits);

    /// <summary>Промахов кэша (счётчик для тестов и диагностики).</summary>
    public long CacheMisses => Interlocked.Read(ref _misses);

    /// <summary>Инвалидаций (счётчик для тестов и диагностики).</summary>
    public long Invalidations => Interlocked.Read(ref _invalidations);

    /// <inheritdoc/>
    public bool SupportsPosixPaths => _inner.SupportsPosixPaths;

    /// <inheritdoc/>
    public FsCapabilities Capabilities => _inner.Capabilities;

    /// <inheritdoc/>
    public bool SupportsUnixPermissions => _inner.SupportsUnixPermissions;

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots()
    {
        lock (_gate)
        {
            if (_roots is { } cached && !cached.IsExpired) { Hit(); return cached.Value; }
        }
        Miss();
        var roots = _inner.GetRoots();
        lock (_gate) _roots = new Timed<IReadOnlyList<string>>(roots, Expiry());
        return roots;
    }

    /// <inheritdoc/>
    public FileEntry? GetFileInfo(string path)
    {
        lock (_gate)
        {
            if (_info.TryGetValue(path, out var cached) && !cached.IsExpired) { Hit(); return cached.Value; }
        }
        Miss();
        var entry = _inner.GetFileInfo(path);
        lock (_gate) _info[path] = new Timed<FileEntry?>(entry, Expiry());
        return entry;
    }

    /// <inheritdoc/>
    public bool Exists(string path)
    {
        lock (_gate)
        {
            if (_exists.TryGetValue(path, out var cached) && !cached.IsExpired) { Hit(); return cached.Value; }
        }
        Miss();
        var value = _inner.Exists(path);
        lock (_gate) _exists[path] = new Timed<bool>(value, Expiry());
        return value;
    }

    /// <inheritdoc/>
    public bool IsDirectory(string path)
    {
        lock (_gate)
        {
            if (_isDir.TryGetValue(path, out var cached) && !cached.IsExpired) { Hit(); return cached.Value; }
        }
        Miss();
        var value = _inner.IsDirectory(path);
        lock (_gate) _isDir[path] = new Timed<bool>(value, Expiry());
        return value;
    }

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var key = new DirListKey(path, options);
        lock (_gate)
        {
            if (_lists.TryGetValue(key, out var cached) && !cached.IsExpired) { Hit(); return cached.Value; }
        }
        Miss();
        var list = _inner.ListDirectory(path, options);
        lock (_gate) _lists[key] = new Timed<IReadOnlyList<FileEntry>>(list, Expiry());
        return list;
    }

    // ==================== Мутирующие операции с инвалидацией ====================

    /// <inheritdoc/>
    public void CreateDirectory(string path)
    {
        _inner.CreateDirectory(path);
        InvalidateChain(path);
    }

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        var created = _inner.CreateFile(path);
        if (created) InvalidateChain(path);
        return created;
    }

    /// <inheritdoc/>
    public void Move(string source, string dest)
    {
        _inner.Move(source, dest);
        InvalidateChain(source);
        InvalidateChain(dest);
    }

    /// <inheritdoc/>
    public void Move(string source, string dest, bool overwrite)
    {
        _inner.Move(source, dest, overwrite);
        InvalidateChain(source);
        InvalidateChain(dest);
    }

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        _inner.CopyFile(sourceFile, destFile, overwrite);
        InvalidateChain(destFile);
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        _inner.CopyDirectory(sourceDir, destDir, overwrite);
        InvalidateChain(destDir);
    }

    /// <inheritdoc/>
    public void DeleteFile(string path)
    {
        _inner.DeleteFile(path);
        InvalidateChain(path);
    }

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        _inner.DeleteDirectory(path);
        InvalidateChain(path);
    }

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        _inner.WriteAllBytes(path, data);
        InvalidateChain(path);
    }

    /// <inheritdoc/>
    public void WriteAllText(string path, string text)
    {
        _inner.WriteAllText(path, text);
        InvalidateChain(path);
    }

    /// <inheritdoc/>
    public void SetAttributes(string path, FileAttributes attributes)
    {
        _inner.SetAttributes(path, attributes);
        InvalidatePath(path);
    }

    /// <inheritdoc/>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        _inner.SetFileTimes(path, created, lastAccess, lastWrite);
        InvalidatePath(path);
    }

    /// <inheritdoc/>
    public void SetUnixMode(string path, int mode)
    {
        _inner.SetUnixMode(path, mode);
        InvalidatePath(path);
    }

    /// <summary>
    /// Открывает поток записи; при disposal инвалидирует кэш записанного пути
    /// (важно для провайдеров с настоящим потоковым API, где запись фиксируется
    /// вне <see cref="WriteAllBytes"/>).
    /// </summary>
    public Stream OpenWrite(string path)
    {
        var stream = _inner.OpenWrite(path);
        return new InvalidateOnDisposeStream(stream, () => InvalidateChain(path));
    }

    // ==================== Операции чтения — без кэша ====================

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => _inner.GetFreeSpace(path);

    /// <inheritdoc/>
    public string ReadAllText(string path) => _inner.ReadAllText(path);

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path) => _inner.ReadAllBytes(path);

    /// <inheritdoc/>
    public Stream OpenRead(string path) => _inner.OpenRead(path);

    /// <inheritdoc/>
    public int GetUnixMode(string path) => _inner.GetUnixMode(path);

    /// <inheritdoc/>
    public FileTimes GetFileTimes(string path) => _inner.GetFileTimes(path);

    /// <inheritdoc/>
    public FileAttributes GetAttributes(string path) => _inner.GetAttributes(path);

    // ==================== Инвалидация ====================

    /// <summary>Полная очистка кэша (например, при глобальном обновлении).</summary>
    public void Invalidate()
    {
        lock (_gate)
        {
            _info.Clear();
            _exists.Clear();
            _isDir.Clear();
            _lists.Clear();
            _roots = null;
        }
        Interlocked.Increment(ref _invalidations);
    }

    /// <summary>
    /// Инвалидирует записи одного пути: снимок элемента и списки содержимого
    /// его каталога и родительского каталога (атрибуты/дат элемента видны
    /// в снимках соответствующих записей).
    /// </summary>
    public void InvalidatePath(string path)
    {
        lock (_gate)
        {
            _info.Remove(path);
            _exists.Remove(path);
            _isDir.Remove(path);
            RemoveLists(k => k.Dir == path || k.Dir == ParentOf(path));
        }
        Interlocked.Increment(ref _invalidations);
    }

    /// <summary>
    /// Инвалидирует путь и всех предков: снимки метаданных каждого уровня и
    /// списки содержимого каждого каталога на пути (создание/удаление элемента
    /// меняет и содержимое родителя, и его собственный снимок).
    /// </summary>
    private void InvalidateChain(string path)
    {
        lock (_gate)
        {
            foreach (var ancestor in Ancestors(path))
            {
                _info.Remove(ancestor);
                _exists.Remove(ancestor);
                _isDir.Remove(ancestor);
                RemoveLists(k => k.Dir == ancestor);
            }
        }
        Interlocked.Increment(ref _invalidations);
    }

    /// <summary>Удаляет из кэша списков все записи, удовлетворяющие предикату.</summary>
    private void RemoveLists(Func<DirListKey, bool> predicate)
    {
        List<DirListKey>? toRemove = null;
        foreach (var key in _lists.Keys)
            if (predicate(key)) (toRemove ??= []).Add(key);
        if (toRemove is not null)
            foreach (var key in toRemove) _lists.Remove(key);
    }

    /// <summary>Родительский каталог пути или null (корень/нет разделителя).</summary>
    private static string? ParentOf(string path)
    {
        var idx = path.LastIndexOfAny(Separators);
        return idx > 0 ? path[..idx] : null;
    }

    /// <summary>Путь и все его предки до корня (включая корень POSIX/диска).</summary>
    private static IEnumerable<string> Ancestors(string path)
    {
        yield return path;
        var cur = path;
        while (true)
        {
            var idx = cur.LastIndexOfAny(Separators);
            if (idx < 0)
            {
                // Корень диска Windows без разделителя («C:») — добавляем «C:\».
                if (cur.Length == 2 && cur[1] == ':') yield return cur + "\\";
                yield break;
            }
            if (idx == 0) { yield return "/"; yield break; }
            cur = cur[..idx];
            yield return cur;
        }
    }

    private long Expiry() => Environment.TickCount64 + _ttlMs;

    private void Hit() => Interlocked.Increment(ref _hits);

    private void Miss() => Interlocked.Increment(ref _misses);

    /// <summary>Значение с моментом истечения.</summary>
    private readonly record struct Timed<T>(T Value, long ExpiresAtTicks)
    {
        public bool IsExpired => Environment.TickCount64 >= ExpiresAtTicks;
    }

    /// <summary>Ключ кэша перечисления каталога.</summary>
    private readonly record struct DirListKey(string Dir, DirectoryListOptions Options);

    /// <summary>
    /// Поток-обёртка: при disposal вызывает инвалидацию кэша
    /// (используется в <see cref="OpenWrite"/>).
    /// </summary>
    private sealed class InvalidateOnDisposeStream : Stream
    {
        private readonly Stream _inner;
        private readonly Action _onDispose;
        private bool _disposed;

        public InvalidateOnDisposeStream(Stream inner, Action onDispose)
        {
            _inner = inner;
            _onDispose = onDispose;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }

        public override void Flush() => _inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => _inner.WriteAsync(buffer, offset, count, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                _inner.Dispose();
                _onDispose();
            }
            base.Dispose(disposing);
        }
    }
}