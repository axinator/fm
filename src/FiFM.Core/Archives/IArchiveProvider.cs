namespace FiFM.Core.Archives;

/// <summary>
/// Поставщик содержимого архивного формата (стиль «архивы как папки» TC/MC).
/// Реализации: <see cref="ZipArchiveProvider"/>, <see cref="GzipArchiveProvider"/>.
/// </summary>
public interface IArchiveProvider
{
    /// <summary>Формат, поддерживаемый поставщиком (например, "zip").</summary>
    string Format { get; }

    /// <summary>Проверяет, может ли поставщик открыть указанный файл архива.</summary>
    bool CanOpen(string archiveFile);

    /// <summary>Списывает содержимое архива; бросает, если архив повреждён или не открыт.</summary>
    IReadOnlyList<ArchiveEntry> List(string archiveFile);

    /// <summary>Открывает файл архива на чтение; бросает для каталогов.</summary>
    Stream OpenEntry(string archiveFile, string entryName);

    /// <summary>
    /// Извлекает запись (файл или каталог рекурсивно) в целевой каталог.
    /// Возвращает количество извлечённых файлов.
    /// </summary>
    int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite);
}