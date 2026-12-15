namespace FiFM.Core;

/// <summary>
/// Подсчёт размеров каталогов (PNL-05): рекурсивный обход через <see cref="IFileSystem"/>
/// с ограничением глубины и защитой от циклов ( junction'ы/симлинки ).
/// Возвращает суммарный размер файлов и количество файлов/каталогов.
/// </summary>
public sealed class DirectorySizeService
{
    /// <summary>Результат измерения каталога.</summary>
    /// <param name="TotalBytes">Суммарный размер всех файлов (рекурсивно).</param>
    /// <param name="FileCount">Количество файлов.</param>
    /// <param name="DirectoryCount">Количество вложенных каталогов (без корневого).</param>
    /// <param name="ErrorCount">Число каталогов, недоступных для обхода.</param>
    public sealed record Result(long TotalBytes, int FileCount, int DirectoryCount, int ErrorCount)
    {
        /// <summary>Человекочитаемый размер (<see cref="FileEntry.FormatSize"/>).</summary>
        public string SizeText => FileEntry.FormatSize(TotalBytes);
    }

    /// <summary>Максимальная глубина обхода (страховка от гигантских деревьев).</summary>
    public const int DefaultMaxDepth = 20;

    private readonly IFileSystem _fs;

    public DirectorySizeService(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
    }

    /// <summary>Измеряет каталог <paramref name="path"/> рекурсивно.</summary>
    public Result Measure(string path, int maxDepth = DefaultMaxDepth)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Путь не задан.", nameof(path));

        long bytes = 0;
        int files = 0, dirs = 0, errors = 0;
        var visited = new HashSet<string>(StringComparer.Ordinal) { path };
        Walk(path, 0, maxDepth, visited, ref bytes, ref files, ref dirs, ref errors);
        return new Result(bytes, files, dirs, errors);
    }

    private void Walk(string dir, int depth, int maxDepth, HashSet<string> visited,
        ref long bytes, ref int files, ref int dirs, ref int errors)
    {
        IReadOnlyList<FileEntry> entries;
        try
        {
            entries = _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true));
        }
        catch
        {
            errors++;
            return;
        }

        foreach (var entry in entries)
        {
            if (entry.IsParent) continue;
            if (entry.IsDirectory)
            {
                if (depth >= maxDepth) continue;
                // visited не даём обходить одни и те же пути повторно (защита от циклов)
                if (!visited.Add(entry.FullPath)) continue;
                dirs++;
                Walk(entry.FullPath, depth + 1, maxDepth, visited, ref bytes, ref files, ref dirs, ref errors);
            }
            else
            {
                files++;
                bytes += entry.Size;
            }
        }
    }
}