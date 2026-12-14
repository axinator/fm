using System.IO.Enumeration;

namespace FiFM.Core;

/// <summary>Запись индекса каталога: путь, размер, дата изменения, атрибуты.</summary>
public sealed record DirectoryIndexEntry(
    string FullPath,
    string Directory,
    string Name,
    bool IsDirectory,
    long Size,
    DateTime Modified,
    System.IO.FileAttributes Attributes);

/// <summary>
/// SRCH-03: кэширующий индекс каталогов (аналог TC Index search).
/// Индекс обходит дерево каталогов и строит словарь «имя → список путей»
/// для быстрого повторного поиска по имени без повторного обхода ФС.
/// Индекс хранится в памяти процесса и может быть сброшен.
/// </summary>
public sealed class DirectoryIndex
{
    /// <summary>Глубина обхода (число уровней от корня); 0 — без ограничения.</summary>
    private const int DefaultMaxDepth = 8;

    /// <summary>Максимум записей на один каталог (защита от гигантских каталогов).</summary>
    private const int MaxEntriesPerDirectory = 50_000;

    private readonly IFileSystem _fs;

    /// <summary>Корни индекса: каталог → отсортированный список имён (нижний регистр).</summary>
    private readonly Dictionary<string, List<IndexRecord>> _byDirectory =
        new(StringComparer.Ordinal);

    /// <summary>Имена (в нижнем регистре) → полный путь, для быстрого совпадения.</summary>
    private readonly Dictionary<string, List<string>> _byName =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Общие ошибки обхода при построении индекса.</summary>
    private readonly List<string> _errors = new();

    /// <summary>Признак необходимости перестроения (после сброса).</summary>
    private bool _stale;

    private readonly record struct IndexRecord(string FullPath, string Name, bool IsDirectory);

    public DirectoryIndex(IFileSystem fs)
    {
        _fs = fs;
    }

    /// <summary>Ошибки, возникшие при построении индекса (не фатальные).</summary>
    public IReadOnlyList<string> Errors => _errors;

    /// <summary>Количество проиндексированных записей.</summary>
    public int Count => _byDirectory.Values.Sum(v => v.Count);

    /// <summary>
    /// Строит (или перезаполняет) индекс для указанного корня.
    /// Рекурсия идёт не глубже <paramref name="maxDepth"/> уровней
    /// (0 — без ограничения). Ошибки доступа собираются в <see cref="Errors"/>.
    /// </summary>
    public void Build(string root, int maxDepth = DefaultMaxDepth,
        CancellationToken cancellationToken = default)
    {
        _byDirectory.Clear();
        _byName.Clear();
        _errors.Clear();
        _stale = false;

        if (!Directory.Exists(root) && !root.Contains('/') && !root.Contains('\\'))
            return; // путь не существует — индекс пуст

        var rootDir = System.IO.Path.GetFullPath(root);
        var queue = new Stack<(string Dir, int Depth)>();
        queue.Push((rootDir, 0));

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (dir, depth) = queue.Pop();

            IReadOnlyList<FileEntry> items;
            try
            {
                items = _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true));
            }
            catch (Exception ex)
            {
                _errors.Add($"{dir}: {ex.Message}");
                continue;
            }

            var records = new List<IndexRecord>(Math.Min(items.Count, MaxEntriesPerDirectory));
            var truncated = false;

            foreach (var e in items)
            {
                if (records.Count >= MaxEntriesPerDirectory)
                {
                    truncated = true;
                    break;
                }

                var rec = new IndexRecord(e.FullPath, e.Name, e.IsDirectory);
                records.Add(rec);
                AddName(e.Name, e.FullPath);

                if (e.IsDirectory && (maxDepth <= 0 || depth + 1 < maxDepth))
                    queue.Push((e.FullPath, depth + 1));
            }

            if (truncated)
                _errors.Add($"{dir}: превышен лимит записей ({MaxEntriesPerDirectory})");

            _byDirectory[dir] = records;
        }
    }

    /// <summary>Сбрасывает индекс (следующий поиск перестроит его).</summary>
    public void Reset()
    {
        _byDirectory.Clear();
        _byName.Clear();
        _errors.Clear();
        _stale = true;
    }

    /// <summary>
    /// Быстрый поиск по имени в проиндексированных каталогах.
    /// Поддерживает простые маски (`*.txt`) и regex (`^file\d+`, если useRegex).
    /// Возвращает пути совпадений; при пустом индексе — пустой список.
    /// </summary>
    public IReadOnlyList<string> FindByName(string mask, bool useRegex = false,
        bool caseSensitive = false, CancellationToken cancellationToken = default)
    {
        if (_stale)
            throw new InvalidOperationException("Индекс сброшен — вызовите Build перед поиском.");

        var hits = new List<string>();
        var matcher = BuildNameMatcher(mask, useRegex, caseSensitive);

        foreach (var (_, records) in _byDirectory)
        {
            foreach (var rec in records)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (matcher(rec.Name))
                    hits.Add(rec.FullPath);
            }
        }

        return hits;
    }

    /// <summary>Индексирован ли каталог.</summary>
    public bool IsIndexed(string directory)
    {
        var full = System.IO.Path.GetFullPath(directory);
        return _byDirectory.ContainsKey(full);
    }

    private void AddName(string name, string fullPath)
    {
        if (!_byName.TryGetValue(name, out var list))
        {
            list = new List<string>();
            _byName[name] = list;
        }
        list.Add(fullPath);
    }

    private static Func<string, bool> BuildNameMatcher(string mask, bool useRegex, bool caseSensitive)
    {
        if (useRegex)
        {
            var regex = new System.Text.RegularExpressions.Regex(mask,
                caseSensitive ? System.Text.RegularExpressions.RegexOptions.None
                              : System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return s => regex.IsMatch(s);
        }

        var simple = mask;
        return s => FileSystemName.MatchesSimpleExpression(simple, s, ignoreCase: !caseSensitive);
    }
}