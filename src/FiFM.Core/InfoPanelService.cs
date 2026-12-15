using System.Text;

namespace FiFM.Core;

/// <summary>
/// Сервис информационной панели (PNL-02, Ctrl+L): сводка по текущему
/// каталогу — количество файлов/каталогов, суммарный размер, сведения
/// о выделении и свободном месте на диске. Работает на данных уже
/// загруженного списка (<see cref="PanelModel"/>), без рекурсии.
/// </summary>
public static class InfoPanelService
{
    /// <summary>Строит текст информационной панели для списка entries и выделения selected.</summary>
    public static string BuildSummary(IFileSystem fs, string path, IReadOnlyList<FileEntry> entries, IReadOnlyCollection<string> selected)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(selected);

        var sb = new StringBuilder();

        // Элемент «..» в подсчёт каталогов не включаем.
        var dirs = entries.Count(e => e.IsDirectory && !e.IsParent);
        var files = entries.Count(e => !e.IsDirectory);
        var filesSize = entries.Where(e => !e.IsDirectory).Sum(e => e.Size);

        sb.AppendLine($"Каталог: {path}");
        sb.AppendLine($"Элементов: {entries.Count(e => !e.IsParent)} (каталогов: {dirs}, файлов: {files})");
        sb.AppendLine($"Размер файлов: {FileEntry.FormatSize(filesSize)}");

        // Выделение (без элемента «..»).
        var sel = entries.Where(e => selected.Contains(e.FullPath) && !e.IsParent).ToList();
        if (sel.Count > 0)
        {
            var selSize = sel.Where(e => !e.IsDirectory).Sum(e => e.Size);
            var selDirs = sel.Count(e => e.IsDirectory);
            sb.AppendLine($"Выделено: {sel.Count} элемент(ов) — каталогов: {selDirs}, размер файлов: {FileEntry.FormatSize(selSize)}");
        }
        else
        {
            sb.AppendLine("Выделено: нет");
        }

        // Свободное место: может быть недоступно для сетевых провайдеров.
        try
        {
            var free = fs.GetFreeSpace(path);
            if (free > 0) sb.AppendLine($"Свободно на диске: {FileEntry.FormatSize(free)}");
        }
        catch
        {
            // провайдер не поддерживает — строку пропускаем
        }

        return sb.ToString();
    }
}