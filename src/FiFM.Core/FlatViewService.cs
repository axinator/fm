namespace FiFM.Core;

/// <summary>
/// Плоский вид каталога (PNL-03): разворачивает дерево подкаталогов
/// в плоский список строк с глубиной (как «flat view» в TC/NC).
/// Ограничения: глубина обхода (<see cref="DefaultMaxDepth"/>), защита
/// от циклов ссылок по абсолютным путям, фильтр скрытых — на выбор.
/// </summary>
public sealed class FlatViewService
{
    /// <summary>Строка плоского вида: запись и её глубина в дереве.</summary>
    public sealed record FlatEntry(FileEntry Entry, int Depth);

    /// <summary>Глубина обхода по умолчанию (каталог первого уровня — глубина 0).</summary>
    public const int DefaultMaxDepth = 5;

    /// <summary>Максимум строк, чтобы не положить UI на гигантских деревьях.</summary>
    public const int MaxRows = 50_000;

    private readonly IFileSystem _fs;

    public FlatViewService(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
    }

    /// <summary>
    /// Строит плоский список: сами элементы каталога + рекурсивно содержимое
    /// подкаталогов (без записей «..»). Скрытые файлы включаются по options.ShowHidden.
    /// </summary>
    public IReadOnlyList<FlatEntry> Build(string path, bool showHidden = false, int maxDepth = DefaultMaxDepth)
    {
        var result = new List<FlatEntry>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { path };
        Walk(path, 0, showHidden, maxDepth, visited, result);
        return result;
    }

    private void Walk(string dir, int depth, bool showHidden, int maxDepth, HashSet<string> visited, List<FlatEntry> result)
    {
        if (result.Count >= MaxRows) return;

        IReadOnlyList<FileEntry> entries;
        try
        {
            entries = _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: showHidden));
        }
        catch
        {
            return; // недоступный каталог пропускаем
        }

        foreach (var entry in entries)
        {
            if (entry.IsParent) continue;
            result.Add(new FlatEntry(entry, depth));
            if (result.Count >= MaxRows) return;

            if (entry.IsDirectory && depth < maxDepth && visited.Add(entry.FullPath))
                Walk(entry.FullPath, depth + 1, showHidden, maxDepth, visited, result);
        }
    }
}