namespace FiFM.Core;

/// <summary>
/// Полностью рабочая in-memory реализация <see cref="IFileSystem"/>.
/// Служит «мок-провайдером» для тестов (list/copy/delete/rename через интерфейс),
/// а также может использоваться как демонстрационный источник файлов.
/// Пути-normalизуются в POSIX-стиль с корнем «/».
/// </summary>
public sealed class InMemoryFileSystem : IFileSystem
{
    // Каталог «/» существует всегда
    private readonly HashSet<string> _dirs = ["/"];
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly Dictionary<string, FileAttributes> _attrs = [];

    // Режимы Unix-прав (0..511); отсутствие — значение по умолчанию для типа
    private readonly Dictionary<string, int> _modes = [];
    private readonly DateTime _now = DateTime.UtcNow;

    // Даты/время элементов (META-01); отсутствие — дата создания ФС
    private readonly Dictionary<string, FileTimes> _times = [];

    /// <inheritdoc/>
    public bool SupportsPosixPaths => true;

    /// <inheritdoc/>
    /// <remarks>
    /// Виртуальная in-memory ФС: полный набор локальных возможностей,
    /// плюс POSIX-пути и Unix-права; потоковое чтение — из памяти.
    /// </remarks>
    public FsCapabilities Capabilities => new(
        FsCapabilityKind.PosixPaths |
        FsCapabilityKind.UnixPermissions |
        FsCapabilityKind.Move |
        FsCapabilityKind.CreateDirectory |
        FsCapabilityKind.CreateFile |
        FsCapabilityKind.DeleteFile |
        FsCapabilityKind.DeleteDirectory |
        FsCapabilityKind.FreeSpace |
        FsCapabilityKind.CopyDirectory |
        FsCapabilityKind.Streaming |
        FsCapabilityKind.ReliableTransport |
        FsCapabilityKind.FileTimes |
        FsCapabilityKind.Attributes);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => ["/"];

    /// <inheritdoc/>
    public bool Exists(string path)
    {
        var p = Normalize(path);
        return _dirs.Contains(p) || _files.ContainsKey(p);
    }

    /// <inheritdoc/>
    public bool IsDirectory(string path) => _dirs.Contains(Normalize(path));

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var dir = Normalize(path);
        if (!_dirs.Contains(dir))
            throw new DirectoryNotFoundException($"Каталог не найден: {dir}");

        var result = new List<FileEntry>();
        var prefix = dir == "/" ? "/" : dir + "/";

        // Дочерние каталоги
        foreach (var d in _dirs)
        {
            if (d == dir || !d.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = d[prefix.Length..];
            if (rest.Length == 0 || rest.Contains('/')) continue; // только непосредственные
            if (!Accept(rest, options)) continue;
            result.Add(MakeEntry(d, isDirectory: true));
        }

        // Дочерние файлы
        foreach (var f in _files.Keys)
        {
            if (!f.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = f[prefix.Length..];
            if (rest.Length == 0 || rest.Contains('/')) continue;
            if (!Accept(rest, options)) continue;
            result.Add(MakeEntry(f, isDirectory: false));
        }

        return result
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc/>
    public void CreateDirectory(string path)
    {
        var p = Normalize(path);
        if (p == "/") return;

        // Создаём каталог и всех предков
        var current = "";
        foreach (var segment in p.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current += "/" + segment;
            _dirs.Add(current);
        }
    }

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        var p = Normalize(path);
        if (_files.ContainsKey(p)) return false;

        // Родительский каталог должен существовать
        var parent = Parent(p);
        if (parent is not null && !_dirs.Contains(parent))
            throw new DirectoryNotFoundException($"Родительский каталог не найден: {parent}");

        _files[p] = [];
        _times[p] = new FileTimes(_now, _now, _now);
        return true;
    }

    /// <inheritdoc/>
    /// <inheritdoc/>
    /// <remarks>Перезапись приёмника (OPS-09): удалить существующий и переместить.</remarks>
    public void Move(string source, string dest, bool overwrite)
    {
        if (overwrite && Exists(dest)) DeleteFile(dest);
        Move(source, dest);
    }

    public void Move(string source, string dest)
    {
        var src = Normalize(source);
        var dst = Normalize(dest);

        if (_files.TryGetValue(src, out var content))
        {
            _files.Remove(src);
            _files[dst] = content;
            if (_attrs.TryGetValue(src, out var a))
            {
                _attrs.Remove(src);
                _attrs[dst] = a;
            }
            if (_modes.TryGetValue(src, out var m))
            {
                _modes.Remove(src);
                _modes[dst] = m;
            }
            if (_times.TryGetValue(src, out var t))
            {
                _times.Remove(src);
                _times[dst] = t;
            }
            return;
        }

        if (_dirs.Contains(src))
        {
            // Перемещение каталога: переименуем его и всех potomков
            var prefix = src == "/" ? "/" : src + "/";
            foreach (var d in _dirs.Where(d => d.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                _dirs.Remove(d);
                _dirs.Add(dst + d[src.Length..]);
            }
            _dirs.Remove(src);
            _dirs.Add(dst);

            foreach (var f in _files.Keys.Where(f => f.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                var content2 = _files[f];
                _files.Remove(f);
                _files[dst + f[src.Length..]] = content2;
            }

            // Режимы перемещаются вместе с каталогами и файлами
            foreach (var m in _modes.Keys.Where(m => m.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                _modes[dst + m[src.Length..]] = _modes[m];
                _modes.Remove(m);
            }
            if (_modes.TryGetValue(src, out var sm))
            {
                _modes.Remove(src);
                _modes[dst] = sm;
            }

            // Даты перемещаются вместе с каталогами и файлами
            foreach (var t in _times.Keys.Where(t => t.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            {
                _times[dst + t[src.Length..]] = _times[t];
                _times.Remove(t);
            }
            if (_times.TryGetValue(src, out var st))
            {
                _times.Remove(src);
                _times[dst] = st;
            }
            return;
        }

        throw new FileNotFoundException($"Элемент не найден: {src}");
    }

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        var src = Normalize(sourceFile);
        var dst = Normalize(destFile);
        if (!_files.TryGetValue(src, out var content))
            throw new FileNotFoundException($"Файл не найден: {src}");
        if (!overwrite && _files.ContainsKey(dst))
            throw new IOException($"Файл уже существует: {dst}");

        _files[dst] = (byte[])content.Clone();
        if (_attrs.TryGetValue(src, out var a)) _attrs[dst] = a;
        if (_modes.TryGetValue(src, out var m)) _modes[dst] = m;
        if (_times.TryGetValue(src, out var t)) _times[dst] = t;
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        var src = Normalize(sourceDir);
        var dst = Normalize(destDir);
        if (!_dirs.Contains(src))
            throw new DirectoryNotFoundException($"Каталог не найден: {src}");

        CreateDirectory(dst);
        var prefix = src == "/" ? "/" : src + "/";

        // Непосредственные дочерние файлы
        foreach (var f in _files.Keys.ToList())
        {
            if (!f.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = f[prefix.Length..];
            if (rest.Length == 0 || rest.Contains('/')) continue;
            CopyFile(f, dst + "/" + rest, overwrite);
        }

        // Непосредственные дочерние каталоги (рекурсивно)
        foreach (var d in _dirs.ToList())
        {
            if (d == src || !d.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var rest = d[prefix.Length..];
            if (rest.Length == 0 || rest.Contains('/')) continue;
            CopyDirectory(d, dst + "/" + rest, overwrite);
        }
    }

    /// <inheritdoc/>
    public void DeleteFile(string path)
    {
        var p = Normalize(path);
        if (!_files.Remove(p))
            throw new FileNotFoundException($"Файл не найден: {p}");
        _attrs.Remove(p);
        _modes.Remove(p);
        _times.Remove(p);
    }

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        var p = Normalize(path);
        if (p == "/")
            throw new IOException("Нельзя удалить корневой каталог");
        if (!_dirs.Contains(p))
            throw new DirectoryNotFoundException($"Каталог не найден: {p}");

        var prefix = p == "/" ? "/" : p + "/";
        foreach (var d in _dirs.Where(d => d.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _dirs.Remove(d);
        foreach (var f in _files.Keys.Where(f => f.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _files.Remove(f);
        foreach (var m in _modes.Keys.Where(m => m.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _modes.Remove(m);
        foreach (var t in _times.Keys.Where(t => t.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _times.Remove(t);
        _modes.Remove(p);
        _dirs.Remove(p);
    }

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => 1024L * 1024 * 1024 * 1024; // 1 ТБ

    /// <inheritdoc/>
    public string ReadAllText(string path) =>
        System.Text.Encoding.UTF8.GetString(ReadAllBytes(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path)
    {
        var p = Normalize(path);
        return _files.TryGetValue(p, out var content)
            ? (byte[])content.Clone()
            : throw new FileNotFoundException($"Файл не найден: {p}");
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Поток поверх копии содержимого: хранилище отдаёт копию, чтобы
    /// вызывающий не мог изменить состояние ФС напрямую.
    /// </remarks>
    public Stream OpenRead(string path) => new MemoryStream(ReadAllBytes(path), writable: false);

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        var p = Normalize(path);
        var parent = Parent(p);
        if (parent is not null && !_dirs.Contains(parent))
            throw new DirectoryNotFoundException($"Родительский каталог не найден: {parent}");
        _files[p] = (byte[])data.Clone();
        // Перезапись обновляет дату записи (META-01)
        _times[p] = _times.TryGetValue(p, out var t)
            ? t with { LastWrite = _now }
            : new FileTimes(_now, _now, _now);
    }

    /// <inheritdoc/>
    /// <remarks>Адаптер: буферизует и фиксирует содержимое при disposal.</remarks>
    public Stream OpenWrite(string path) => new WriteBackStream(this, path);

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) =>
        WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));

    /// <inheritdoc/>
    /// <remarks>META-02: атрибуты хранятся в словаре; по умолчанию — Normal.</remarks>
    public void SetAttributes(string path, FileAttributes attributes)
    {
        if (!Exists(path))
            throw new FileNotFoundException($"Элемент не найден: {path}", path);
        _attrs[Normalize(path)] = attributes;
    }

    /// <inheritdoc/>
    /// <remarks>META-02: атрибуты хранятся в словаре; по умолчанию — Normal.</remarks>
    public FileAttributes GetAttributes(string path) =>
        _attrs.TryGetValue(Normalize(path), out var attributes)
            ? attributes
            : FileAttributes.Normal;
    // ==================== Даты и время (META-01) ====================

    /// <inheritdoc/>
    /// <exception cref="FileNotFoundException">Элемент не найден.</exception>
    /// <remarks>Элементы без явных дат считаются созданными «сейчас».</remarks>
    public FileTimes GetFileTimes(string path)
    {
        var p = Normalize(path);
        if (_times.TryGetValue(p, out var times)) return times;
        if (_dirs.Contains(p) || _files.ContainsKey(p))
            return new FileTimes(_now, _now, _now);
        throw new FileNotFoundException($"Элемент не найден: {path}");
    }

    /// <inheritdoc/>
    /// <exception cref="FileNotFoundException">Элемент не найден.</exception>
    /// <exception cref="ArgumentException">Не задана ни одна дата.</exception>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        var p = Normalize(path);
        if (!_dirs.Contains(p) && !_files.ContainsKey(p))
            throw new FileNotFoundException($"Элемент не найден: {path}");
        if (created is null && lastAccess is null && lastWrite is null)
            throw new ArgumentException("Не задана ни одна дата", nameof(path));

        var current = GetFileTimes(p);
        _times[p] = new FileTimes(
            created ?? current.Created,
            lastAccess ?? current.LastAccess,
            lastWrite ?? current.LastWrite);
    }

    /// <summary>Создаёт файл с указанным содержимым (удобно для тестов).</summary>
    public void SeedFile(string path, string content) => WriteAllText(path, content);

    /// <summary>Создаёт каталог с указанным содержимым (удобно для тестов).</summary>
    public void SeedDirectory(string path) => CreateDirectory(path);

    /// <summary>Формирует FileEntry по пути.</summary>
    private FileEntry MakeEntry(string path, bool isDirectory)
    {
        _attrs.TryGetValue(path, out var attributes);
        long size = isDirectory ? 0 : _files.TryGetValue(path, out var c) ? c.Length : 0;
        return new FileEntry
        {
            FullPath = path,
            Name = path[(path.LastIndexOf('/') + 1)..],
            IsDirectory = isDirectory,
            Size = size,
            Modified = _now,
            Attributes = attributes,
        };
    }

    /// <summary>Учитывает ли имя фильтр и скрытость.</summary>
    private static bool Accept(string name, DirectoryListOptions options)
    {
        if (!options.ShowHidden && name.StartsWith('.', StringComparison.Ordinal))
            return false;
        if (options.FilterMask is { } mask && mask != "*" && !MaskMatcher.Matches(mask, name))
            return false;
        return true;
    }

    // ==================== Unix-права (chmod) ====================

    /// <inheritdoc/>
    public bool SupportsUnixPermissions => true;

    /// <inheritdoc/>
    public int GetUnixMode(string path)
    {
        var p = Normalize(path);
        if (_modes.TryGetValue(p, out var mode)) return mode;
        if (_dirs.Contains(p)) return 0b111101101; // 755 по умолчанию
        if (_files.ContainsKey(p)) return 0b110100100; // 644 по умолчанию
        throw new FileNotFoundException($"Элемент не найден: {path}");
    }

    /// <inheritdoc/>
    public void SetUnixMode(string path, int mode)
    {
        var p = Normalize(path);
        if (!_dirs.Contains(p) && !_files.ContainsKey(p))
            throw new FileNotFoundException($"Элемент не найден: {path}");
        _modes[p] = mode & 0b111111111;
    }

    /// <summary>Родительский каталог пути; null для корня.</summary>
    private static string? Parent(string path)
    {
        var idx = path.LastIndexOf('/');
        if (idx <= 0) return null; // корень или «/x»
        return path[..idx];
    }

    /// <summary>Нормализует путь в POSIX-вид с корнем «/».</summary>
    private static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var normalized = path.Replace('\\', '/');

        // Схлопываем повторные слеши и обрабатываем «.»
        var parts = new List<string>();
        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".") continue;
            if (segment == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
                continue;
            }
            parts.Add(segment);
        }
        return "/" + string.Join('/', parts);
    }
}