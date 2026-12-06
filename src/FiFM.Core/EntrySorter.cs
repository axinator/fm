namespace FiFM.Core;

/// <summary>Столбец для сортировки списка файлов.</summary>
public enum SortColumn { Name, Size, Modified, Extension }

/// <summary>Направление сортировки.</summary>
public enum SortDirection { Ascending, Descending }

/// <summary>
/// Сортировка списка <see cref="FileEntry"/>: каталоги всегда первыми,
/// далее — по выбранному столбцу и направлению.
/// </summary>
public static class EntrySorter
{
    /// <summary>Возвращает новый отсортированный список.</summary>
    public static IReadOnlyList<FileEntry> Sort(IReadOnlyList<FileEntry> entries,
        SortColumn column, SortDirection direction)
    {
        var (dirs, files) = (
            entries.Where(e => e.IsDirectory).ToList(),
            entries.Where(e => !e.IsDirectory).ToList());

        files = (column, direction) switch
        {
            (SortColumn.Name, SortDirection.Ascending) =>
                files.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            (SortColumn.Name, SortDirection.Descending) =>
                files.OrderByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            (SortColumn.Size, SortDirection.Ascending) =>
                files.OrderBy(e => e.Size).ToList(),
            (SortColumn.Size, SortDirection.Descending) =>
                files.OrderByDescending(e => e.Size).ToList(),
            (SortColumn.Modified, SortDirection.Ascending) =>
                files.OrderBy(e => e.Modified).ToList(),
            (SortColumn.Modified, SortDirection.Descending) =>
                files.OrderByDescending(e => e.Modified).ToList(),
            (SortColumn.Extension, SortDirection.Ascending) =>
                files.OrderBy(e => Path.GetExtension(e.Name), StringComparer.OrdinalIgnoreCase).ToList(),
            (SortColumn.Extension, SortDirection.Descending) =>
                files.OrderByDescending(e => Path.GetExtension(e.Name), StringComparer.OrdinalIgnoreCase).ToList(),
            _ => files.ToList(), // будущие значения перечисления — без доп. сортировки
        };

        // Каталоги сортируются по имени и всегда идут первыми
        dirs = direction == SortDirection.Ascending
            ? dirs.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : dirs.OrderByDescending(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

        return [.. dirs, .. files];
    }
}
