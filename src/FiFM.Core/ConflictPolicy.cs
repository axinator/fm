namespace FiFM.Core;

/// <summary>Правило разрешения конфликта имён в целевом каталоге (OPS-03).</summary>
public enum ConflictRule
{
    /// <summary>Перезаписать существующий файл.</summary>
    Overwrite,
    /// <summary>Пропустить конфликтующий элемент.</summary>
    Skip,
    /// <summary>Скопировать под уникальным именем «имя (N).расш».</summary>
    Rename,
}

/// <summary>
/// Результат разбора конфликтов: что копировать, с какими новыми именами
/// и что пропущено (OPS-03).
/// </summary>
/// <param name="Items">Элементы для выполнения операции (без пропущенных).</param>
/// <param name="RenameMap">Полный путь источника → новое имя в целевом каталоге.</param>
/// <param name="SkippedNames">Имена пропущенных элементов (для отчёта).</param>
public sealed record ConflictResolution(
    IReadOnlyList<FileEntry> Items,
    IReadOnlyDictionary<string, string> RenameMap,
    IReadOnlyList<string> SkippedNames)
{
    /// <summary>true — есть хотя бы один конфликт (нужен диалог).</summary>
    public bool HasConflicts { get; init; }
}

/// <summary>
/// Разрешение конфликтов копирования/перемещения (OPS-03, стиль TC):
/// генерация уникальных имён и применение правила к списку элементов.
/// </summary>
public static class ConflictPolicy
{
    /// <summary>
    /// Генерирует уникальное имя: «file.txt» → «file (1).txt»,
    /// «file (1).txt» → «file (2).txt» (счётчик продолжается от 1).
    /// </summary>
    public static string GenerateUniqueName(string name, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(exists);

        if (!exists(name)) return name;

        var dot = name.LastIndexOf('.');
        // Точка в начале имени («.gitignore») — часть имени, не расширение
        var hasExtension = dot > 0;
        var stem = hasExtension ? name[..dot] : name;
        var ext = hasExtension ? name[dot..] : string.Empty;

        for (int i = 1; i <= 10000; i++)
        {
            var candidate = $"{stem} ({i}){ext}";
            if (!exists(candidate)) return candidate;
        }
        // Экзотика: 10000 коллизий — возвращаем имя со случайным суффиксом
        return $"{stem} ({Guid.NewGuid():N}){ext}";
    }

    /// <summary>
    /// Имена элементов, уже существующих в целевом каталоге (для диалога конфликтов).
    /// </summary>
    public static IReadOnlyList<string> ConflictingNames(IReadOnlyList<FileEntry> items, string destDir, IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(fs);

        var existing = new HashSet<string>(
            fs.ListDirectory(destDir, new DirectoryListOptions()).Select(e => e.Name),
            StringComparer.Ordinal);
        return items.Where(i => existing.Contains(i.Name)).Select(i => i.Name).ToList();
    }

    /// <summary>
    /// Разбирает конфликты элементов с целевым каталогом и применяет правило.
    /// Конфликт — в целевом каталоге уже есть элемент с таким именем.
    /// </summary>
    /// <param name="items">Элементы для копирования/перемещения.</param>
    /// <param name="destDir">Целевой каталог.</param>
    /// <param name="fs">Целевая файловая система.</param>
    /// <param name="rule">Правило разрешения (для HasConflicts=false не важно).</param>
    public static ConflictResolution Resolve(IReadOnlyList<FileEntry> items, string destDir,
        IFileSystem fs, ConflictRule rule)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(fs);

        var existing = new HashSet<string>(
            fs.ListDirectory(destDir, new DirectoryListOptions())
              .Select(e => e.Name),
            StringComparer.Ordinal);

        var result = new List<FileEntry>(items.Count);
        var renameMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var skipped = new List<string>();
        bool hasConflicts = false;

        foreach (var item in items)
        {
            if (!existing.Contains(item.Name))
            {
                result.Add(item);
                continue;
            }
            hasConflicts = true;
            switch (rule)
            {
                case ConflictRule.Overwrite:
                    result.Add(item); // перезапись — штатное поведение Copy/Move
                    break;
                case ConflictRule.Skip:
                    skipped.Add(item.Name);
                    break;
                case ConflictRule.Rename:
                    var unique = GenerateUniqueName(item.Name, existing.Contains);
                    existing.Add(unique);
                    renameMap[item.FullPath] = unique;
                    result.Add(item);
                    break;
            }
        }

        return new ConflictResolution(result, renameMap, skipped) { HasConflicts = hasConflicts };
    }
}