using SharpCompress.Archives;
using SharpCompress.Common;

namespace FiFM.Core.Archives;

/// <summary>
/// ARC-03: поставщик для архивов 7z и RAR через SharpCompress — только
/// чтение (список, чтение файла, извлечение) с защитой ARC-07 от zip-slip
/// и zip-bomb. Модификация этих форматов не поддерживается библиотекой.
/// </summary>
public sealed class SharpCompressArchiveProvider : IArchiveProvider
{
    private readonly string _format;
    private readonly string _extension;

    /// <summary>Создаёт поставщик формата (например, «7z» с расширением «.7z»).</summary>
    public SharpCompressArchiveProvider(string format, string extension)
    {
        _format = format;
        _extension = extension;
    }

    /// <inheritdoc/>
    public string Format => _format;

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile) =>
        // Сравнение по окончанию имени файла: поддерживает и «.7z»/«.rar», и
        // составные расширения вроде «.tar.bz2»/« .tar.xz»
        System.IO.Path.GetFileName(archiveFile).EndsWith(_extension, StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        using var archive = Open(archiveFile);
        var result = new List<ArchiveEntry>();
        foreach (var entry in archive.Entries)
        {
            if (entry is not IEntry info || info.IsDirectory) continue;
            result.Add(new ArchiveEntry(
                (info.Key ?? string.Empty).Replace('\\', '/'),
                false,
                info.Size,
                info.CompressedSize,
                info.LastModifiedTime is { } modified
                    ? new DateTimeOffset(DateTime.SpecifyKind(modified, DateTimeKind.Utc))
                    : DateTimeOffset.UnixEpoch));
        }
        return result;
    }

    /// <inheritdoc/>
    public Stream OpenEntry(string archiveFile, string entryName)
    {
        using var archive = Open(archiveFile);
        var entry = Find(archive, entryName)
            ?? throw new FileNotFoundException($"Запись не найдена: {entryName}", entryName);
        var memory = new MemoryStream();
        entry.WriteTo(memory);
        memory.Position = 0;
        return memory;
    }

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        using var archive = Open(archiveFile);
        var count = 0;
        foreach (var item in archive.Entries)
        {
            if (item is not IEntry info) continue;
            var name = (info.Key ?? string.Empty).Replace('\\', '/');
            if (!Matches(name, entryName)) continue;

            // ARC-07: защита от zip-slip
            if (!ArchiveSafety.IsSafeEntryName(name) ||
                !ArchiveSafety.IsUnderDestination(destinationDir, name))
                throw new InvalidDataException(
                    $"Небезопасная запись архива (защита от zip-slip): «{name}».");

            if (info.IsDirectory)
            {
                System.IO.Directory.CreateDirectory(
                    System.IO.Path.Combine(destinationDir, name));
                continue;
            }

            // ARC-07: защита от zip-bomb
            if (ArchiveSafety.CheckBomb(info.Size, info.CompressedSize) is string bombReason)
                throw new InvalidDataException(
                    $"Запись «{name}» заблокирована (защита от zip-bomb): {bombReason}");

            var target = System.IO.Path.Combine(destinationDir, name);
            if (System.IO.File.Exists(target) && !overwrite) continue;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            item.WriteToFile(target, new ExtractionOptions { Overwrite = true });
            count++;
        }
        return count;
    }

    /// <summary>Открывает архив SharpCompress; понятная ошибка при неподдерживаемом формате.</summary>
    private static IArchive Open(string archiveFile)
    {
        try
        {
            return ArchiveFactory.OpenArchive(archiveFile, null);
        }
        catch (Exception ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
        {
            throw new InvalidDataException($"Архив повреждён или не поддерживается: {archiveFile}", ex);
        }
    }

    /// <summary>Находит запись по имени (с учётом вложенных путей).</summary>
    private static IArchiveEntry? Find(IArchive archive, string entryName)
    {
        var target = entryName.Replace('\\', '/').Trim('/');
        foreach (var entry in archive.Entries)
        {
            if (entry is not IEntry info) continue;
            var name = (info.Key ?? string.Empty).Replace('\\', '/').Trim('/');
            if (name.Equals(target, StringComparison.OrdinalIgnoreCase))
                return entry;
        }
        return null;
    }

    /// <summary>Сопоставляет запись архива с запрошенным именем (учитывает вложенные пути).</summary>
    private static bool Matches(string fullName, string entryName)
    {
        var a = fullName.TrimEnd('/');
        var b = entryName.TrimEnd('/');
        return a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }
}