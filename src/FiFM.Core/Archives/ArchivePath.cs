namespace FiFM.Core.Archives;

/// <summary>
/// Путь к архиву в виртуальной файловой системе:
/// "zip:C:\path\to\archive.zip" — архив ZIP, "gz:C:\file.txt.gz" — gzip-файл.
/// Используется в качестве «каталога» панели при просмотре содержимого архива.
/// </summary>
public static class ArchivePath
{
    /// <summary>Схема пути к ZIP-архиву.</summary>
    public const string ZipScheme = "zip";

    /// <summary>Схема пути к gzip-файлу.</summary>
    public const string GzScheme = "gz";

    /// <summary>
    /// Универсальная схема пути (ARC-03): форматы без собственной схемы —
    /// 7z, rar, zst и другие, распознаваемые поставщиками.
    /// </summary>
    public const string ArcScheme = "arc";

    /// <summary>Проверяет, является ли путь путём к архиву.</summary>
    public static bool IsArchive(string path) =>
        path.StartsWith(ZipScheme + ":", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(GzScheme + ":", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith(ArcScheme + ":", StringComparison.OrdinalIgnoreCase);

    /// <summary>Создаёт путь к ZIP-архиву.</summary>
    public static string Zip(string archiveFile) => ZipScheme + ":" + archiveFile;

    /// <summary>Создаёт путь к gzip-файлу.</summary>
    public static string Gz(string compressedFile) => GzScheme + ":" + compressedFile;

    /// <summary>Создаёт универсальный путь к архиву (7z/rar/zst и др.).</summary>
    public static string Arc(string archiveFile) => ArcScheme + ":" + archiveFile;

    /// <summary>Извлекает имя архива из пути; null, если путь не архивный.</summary>
    public static string? GetArchiveFile(string path)
    {
        if (!IsArchive(path)) return null;
        return path[(path.IndexOf(':') + 1)..];
    }
}

/// <summary>Запись архива: файл или каталог внутри архива.</summary>
/// <param name="Name">Имя или путь внутри архива.</param>
/// <param name="IsDirectory">Каталог (true) или файл (false).</param>
/// <param name="Size">Несжатый размер в байтах (для каталога — 0).</param>
/// <param name="CompressedSize">Размер в архиве в байтах (для каталога — 0).</param>
/// <param name="Modified">Метка времени изменения.</param>
public sealed record ArchiveEntry(
    string Name,
    bool IsDirectory,
    long Size,
    long CompressedSize,
    DateTimeOffset Modified);