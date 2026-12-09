using System.IO.Compression;

namespace FiFM.Core.Archives;

/// <summary>
/// ARC-01/ARC-02: создание ZIP-архивов и их модификация — упаковка
/// выделенных файлов/каталогов в новый архив, добавление записей в
/// существующий архив и удаление записей (System.IO.Compression).
/// Имена записей: файл — имя файла; каталог — «имя/подпуть/...» (рекурсивно).
/// </summary>
public static class ArchiveCreator
{
    /// <summary>
    /// Создаёт новый ZIP-архив и упаковывает в него перечисленные пути.
    /// </summary>
    /// <param name="archiveFile">Путь создаваемого архива (.zip).</param>
    /// <param name="items">Пути файлов и/или каталогов для упаковки.</param>
    /// <param name="overwrite">Разрешить перезапись существующего архива.</param>
    /// <param name="progress">Необязательный отчёт о прогрессе (доля 0..1).</param>
    /// <returns>Количество добавленных записей (файлов).</returns>
    public static int CreateZip(string archiveFile, IReadOnlyList<string> items,
        bool overwrite = false, Action<double>? progress = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(archiveFile);
        ArgumentNullException.ThrowIfNull(items);

        if (!overwrite && File.Exists(archiveFile))
            throw new IOException($"Архив уже существует: {archiveFile}");

        using var stream = File.Create(archiveFile);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        return AddEntries(zip, items, replace: true, progress);
    }

    /// <summary>
    /// ARC-02: добавляет записи в существующий ZIP-архив (режим Update).
    /// Одноимённые записи заменяются, если <paramref name="replace"/>.
    /// </summary>
    /// <returns>Количество добавленных записей (файлов).</returns>
    public static int AddToZip(string archiveFile, IReadOnlyList<string> items,
        bool replace = true, Action<double>? progress = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(archiveFile);
        ArgumentNullException.ThrowIfNull(items);

        if (!File.Exists(archiveFile))
            throw new FileNotFoundException($"Архив не найден: {archiveFile}", archiveFile);

        using var stream = File.Open(archiveFile, FileMode.Open, FileAccess.ReadWrite);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Update);
        return AddEntries(zip, items, replace, progress);
    }

    /// <summary>
    /// ARC-02: удаляет записи из ZIP-архива по именам (каталоги удаляются
    /// вместе со своим содержимым). Возвращает число удалённых записей.
    /// </summary>
    public static int RemoveFromZip(string archiveFile, IReadOnlyList<string> entryNames)
    {
        ArgumentException.ThrowIfNullOrEmpty(archiveFile);
        ArgumentNullException.ThrowIfNull(entryNames);

        if (!File.Exists(archiveFile))
            throw new FileNotFoundException($"Архив не найден: {archiveFile}", archiveFile);

        using var stream = File.Open(archiveFile, FileMode.Open, FileAccess.ReadWrite);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Update);

        var removed = 0;
        foreach (var name in entryNames)
        {
            var normalized = name.Replace('\\', '/').Trim('/');
            if (normalized.Length == 0) continue;

            // Точное совпадение или всё содержимое каталога «именем/»
            var doomed = zip.Entries
                .Where(e => e.FullName.Replace('\\', '/') is var full
                    && (full.Equals(normalized, StringComparison.OrdinalIgnoreCase)
                        || full.StartsWith(normalized + "/", StringComparison.OrdinalIgnoreCase)))
                .ToList();

            foreach (var entry in doomed)
            {
                entry.Delete();
                removed++;
            }
        }
        return removed;
    }

    /// <summary>Добавляет пути в открытый архив; возвращает число файловых записей.</summary>
    private static int AddEntries(ZipArchive zip, IReadOnlyList<string> items,
        bool replace, Action<double>? progress)
    {
        var added = 0;
        var total = items.Count;
        for (var i = 0; i < total; i++)
        {
            added += AddItem(zip, items[i], replace);
            progress?.Invoke((i + 1) / (double)total);
        }
        return added;
    }

    /// <summary>Добавляет один путь (файл или каталог рекурсивно).</summary>
    private static int AddItem(ZipArchive zip, string path, bool replace)
    {
        if (Directory.Exists(path))
        {
            var rootName = new DirectoryInfo(Path.GetFullPath(path)).Name;
            var count = 0;
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(path, file).Replace('\\', '/');
                count += AddFile(zip, file, rootName + "/" + relative, replace);
            }
            return count;
        }

        if (File.Exists(path))
            return AddFile(zip, path, Path.GetFileName(path), replace);

        throw new FileNotFoundException($"Путь не найден: {path}", path);
    }

    /// <summary>Добавляет файл <paramref name="sourcePath"/> в архив под именем записи <paramref name="entryName"/>.</summary>
    private static int AddFile(ZipArchive zip, string sourcePath, string entryName, bool replace)
    {
        // Заменяем одноимённую запись, если разрешено (в Create-режиме записей ещё нет)
        if (zip.Mode != ZipArchiveMode.Create)
        {
            var existing = zip.GetEntry(entryName);
            if (existing is not null)
            {
                if (!replace) return 0;
                existing.Delete();
            }
        }

        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var source = File.OpenRead(sourcePath);
        using var target = entry.Open();
        source.CopyTo(target);
        return 1;
    }
}