namespace FiFM.Core;

/// <summary>
/// Статусная строка панели (UI-08): единый текст «путь — элементов —
/// выделение — свободно». Чистая функция для тестируемости.
/// </summary>
public static class StatusBarBuilder
{
    /// <summary>
    /// Собирает строку статуса по состоянию панели.
    /// </summary>
    /// <param name="fs">Файловая система панели.</param>
    /// <param name="path">Текущий каталог.</param>
    /// <param name="entries">Элементы текущего каталога.</param>
    /// <param name="selectedCount">Число выделенных элементов.</param>
    /// <param name="selectedBytes">Суммарный размер выделения (байты).</param>
    public static string Build(IFileSystem fs, string path, IReadOnlyList<FileEntry> entries,
        int selectedCount, long selectedBytes)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(entries);

        var parts = new List<string> { path };

        var files = entries.Count(e => !e.IsDirectory);
        var dirs = entries.Count - files;
        parts.Add($"элементов: {entries.Count} (каталогов: {dirs}, файлов: {files})");

        if (selectedCount > 0)
            parts.Add($"выделено: {selectedCount} ({FileEntry.FormatSize(selectedBytes)})");

        if (fs.Capabilities.Has(FsCapabilityKind.FreeSpace))
        {
            var free = fs.GetFreeSpace(path);
            if (free >= 0)
                parts.Add($"свободно: {FileEntry.FormatSize(free)}");
        }

        return string.Join(" | ", parts);
    }
}
