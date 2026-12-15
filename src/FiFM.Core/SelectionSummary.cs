using System.IO;

namespace FiFM.Core;

/// <summary>Строка сводки по расширению: расширение, количество, суммарный размер.</summary>
public sealed record ExtensionStat(string Extension, int Count, long TotalBytes);

/// <summary>Самый большой элемент в выделении.</summary>
public sealed record LargestEntry(string FullPath, long Size);

/// <summary>
/// Сводка по выделению элементов панели (META-04): количество файлов
/// и каталогов, суммарный размер (каталоги — рекурсивно через ФС),
/// разбивка по расширениям, самый большой элемент и число скрытых.
/// </summary>
public static class SelectionSummary
{
    /// <summary>Результат подсчёта сводки.</summary>
    /// <param name="Files">Количество файлов (не каталогов).</param>
    /// <param name="Directories">Количество каталогов (без корневых элементов выделения).</param>
    /// <param name="TotalBytes">Суммарный размер: файлы напрямую, каталоги рекурсивно.</param>
    /// <param name="HiddenCount">Количество скрытых элементов (флаг Hidden).</param>
    /// <param name="Extensions">Разбивка по расширению файлов, по убыванию суммарного размера.</param>
    /// <param name="Largest">Самый большой файл выделения.</param>
    public sealed record Result(
        int Files,
        int Directories,
        long TotalBytes,
        int HiddenCount,
        IReadOnlyList<ExtensionStat> Extensions,
        LargestEntry? Largest)
    {
        /// <summary>Всего элементов (файлы + каталоги).</summary>
        public int TotalEntries => Files + Directories;
    }

    /// <summary>Считает сводку по списку выделенных элементов.</summary>
    public static Result Calculate(IFileSystem fs, IReadOnlyList<FileEntry> selected)
    {
        var files = 0;
        var dirs = 0;
        long total = 0;
        var hidden = 0;
        var extStats = new Dictionary<string, (int Count, long Bytes)>(StringComparer.OrdinalIgnoreCase);
        LargestEntry? largest = null;

        foreach (var entry in selected)
        {
            if (entry.IsHidden) hidden++;

            if (entry.IsDirectory)
            {
                dirs++;
                var (size, count) = RecurseDirectory(fs, entry.FullPath);
                total += size;
                files += count;
                continue;
            }

            files++;
            total += entry.Size;
            if (largest is null || entry.Size > largest.Size)
                largest = new LargestEntry(entry.FullPath, entry.Size);

            var ext = Path.GetExtension(entry.Name);
            if (ext.Length == 0) ext = "(без расширения)";
            var cur = extStats.GetValueOrDefault(ext);
            extStats[ext] = (cur.Count + 1, cur.Bytes + entry.Size);
        }

        var extensions = extStats
            .Select(kv => new ExtensionStat(kv.Key, kv.Value.Count, kv.Value.Bytes))
            .OrderByDescending(s => s.TotalBytes)
            .ToList();

        return new Result(files, dirs, total, hidden, extensions, largest);
    }

    /// <summary>
    /// Рекурсивный обход каталога через ФС: размер и число файлов.
    /// Ошибки доступа пропускаются (деградация вместо исключения).
    /// </summary>
    private static (long Size, int Count) RecurseDirectory(IFileSystem fs, string path)
    {
        long size = 0;
        var count = 0;
        var stack = new Stack<string>();
        stack.Push(path);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IReadOnlyList<FileEntry> entries;
            try
            {
                entries = fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true));
            }
            catch
            {
                continue; // недоступный каталог — пропускаем
            }

            foreach (var e in entries)
            {
                if (e.IsDirectory) stack.Push(e.FullPath);
                else
                {
                    count++;
                    size += e.Size;
                }
            }
        }

        return (size, count);
    }
}
