namespace FiFM.Core;

/// <summary>
/// Группировка списка элементов (PNL-14): раскладывает <see cref="FileEntry"/>
/// в группы «каталог / архивы / изображения / документы / программы / …»
/// с сортировкой внутри групп по выбранному столбцу. Используется панелями
/// вместо плоского списка при включённой группировке.
/// </summary>
public static class EntryGrouper
{
    /// <summary>Заголовки групп в порядке отображения.</summary>
    public static readonly IReadOnlyList<string> GroupHeaders =
    [
        "Каталоги",
        "Архивы",
        "Изображения",
        "Документы",
        "Программы",
        "Прочие файлы",
    ];

    /// <summary>Расширения архивов (с точкой, в нижнем регистре).</summary>
    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".cab", ".iso",
    };

    /// <summary>Расширения изображений.</summary>
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg", ".tiff",
    };

    /// <summary>Расширения документов.</summary>
    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".doc", ".docx", ".odt", ".rtf", ".pdf", ".xls", ".xlsx", ".csv",
    };

    /// <summary>Расширения исполняемых файлов и установщиков.</summary>
    private static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".bat", ".cmd", ".ps1", ".sh", ".apk", ".appimage",
    };

    /// <summary>Группа элементов: заголовок + отсортированный список.</summary>
    public sealed record Group(string Header, IReadOnlyList<FileEntry> Entries);

    /// <summary>Определяет заголовок группы для элемента.</summary>
    public static string GroupOf(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsDirectory) return "Каталоги";
        var ext = System.IO.Path.GetExtension(entry.Name);
        if (ArchiveExtensions.Contains(ext)) return "Архивы";
        if (ImageExtensions.Contains(ext)) return "Изображения";
        if (DocumentExtensions.Contains(ext)) return "Документы";
        if (ProgramExtensions.Contains(ext)) return "Программы";
        return "Прочие файлы";
    }

    /// <summary>
    /// Группирует элементы по <see cref="GroupOf"/>: группы идут в порядке
    /// <see cref="GroupHeaders"/>, пустые группы опускаются, внутри групп —
    /// сортировка <see cref="EntrySorter.Sort"/>.
    /// </summary>
    public static IReadOnlyList<Group> BuildGroups(IEnumerable<FileEntry> entries,
        SortColumn column = SortColumn.Name, SortDirection direction = SortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var buckets = new Dictionary<string, List<FileEntry>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            if (entry.IsParent) continue;
            var header = GroupOf(entry);
            if (!buckets.TryGetValue(header, out var list))
            {
                list = [];
                buckets[header] = list;
            }
            list.Add(entry);
        }

        var result = new List<Group>();
        foreach (var header in GroupHeaders)
        {
            if (!buckets.TryGetValue(header, out var list) || list.Count == 0) continue;
            result.Add(new Group(header, EntrySorter.Sort(list, column, direction)));
        }
        return result;
    }
}