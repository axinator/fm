namespace FiFM.Core;

/// <summary>Состояние элемента при сравнении двух каталогов.</summary>
public enum SyncItemState
{
    /// <summary>Есть только в левом каталоге.</summary>
    OnlyLeft,

    /// <summary>Есть только в правом каталоге.</summary>
    OnlyRight,

    /// <summary>Есть в обоих, но содержимое/размер/время отличаются.</summary>
    Differs,

    /// <summary>Есть в обоих и идентичен.</summary>
    Identical,
}

/// <summary>Элемент сравнения каталогов (относительный путь + состояние).</summary>
public sealed record SyncDiffItem
{
    /// <summary>Относительный путь от корня сравниваемых каталогов.</summary>
    public required string RelativePath { get; init; }

    /// <summary>Признак каталога.</summary>
    public bool IsDirectory { get; init; }

    /// <summary>Состояние элемента.</summary>
    public required SyncItemState State { get; init; }

    /// <summary>Размер левого экземпляра (байты).</summary>
    public long LeftSize { get; init; }

    /// <summary>Размер правого экземпляра (байты).</summary>
    public long RightSize { get; init; }

    /// <summary>Дата изменения левого экземпляра.</summary>
    public DateTime LeftModified { get; init; }

    /// <summary>Дата изменения правого экземпляра.</summary>
    public DateTime RightModified { get; init; }
}

/// <summary>Опции сравнения каталогов.</summary>
/// <param name="CompareContent">Сравнивать содержимое файлов (медленнее, точнее).</param>
/// <param name="TimeToleranceSeconds">Допуск расхождения времени изменения (секунды).</param>
/// <param name="FilterMask">Маска имён для фильтрации (например "*.txt"); null — все.</param>
public readonly record struct SyncCompareOptions(
    bool CompareContent = false,
    int TimeToleranceSeconds = 2,
    string? FilterMask = null);

/// <summary>
/// Сравнение двух каталогов (аналог TC Sync dirs): по имена, размерам,
/// времени изменения и (опционально) содержимому файлов.
/// </summary>
public sealed class DirectoryComparator
{
    private readonly IFileSystem _fs;

    public DirectoryComparator(IFileSystem fs) => _fs = fs;

    /// <summary>
    /// Сравнивает каталоги рекурсивно и возвращает все элементы
    /// (включая идентичные — для полноты картины).
    /// </summary>
    public IReadOnlyList<SyncDiffItem> Compare(string left, string right, SyncCompareOptions? options = null)
    {
        var opts = options ?? new SyncCompareOptions();
        var result = new List<SyncDiffItem>();
        CompareDirs(left, right, "", opts, result);
        return result
            .OrderBy(i => i.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>Рекурсивное сравнение содержимого двух каталогов.
    /// <paramref name="forced"/> — принудительное состояние детей одностороннего
    /// каталога (иначе дети OnlyRight-каталога ошибочно получали OnlyLeft).</summary>
    private void CompareDirs(string left, string right, string prefix, SyncCompareOptions opts, List<SyncDiffItem> result, SyncItemState? forced = null)
    {
        var leftItems = List(left, opts.FilterMask);
        var rightItems = List(right, opts.FilterMask);

        // Объединение имён: слева, справа и общие
        var names = leftItems.Keys
            .Union(rightItems.Keys, StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase);

        foreach (var name in names)
        {
            var rel = prefix.Length == 0 ? name : prefix + "/" + name;
            var hasLeft = leftItems.TryGetValue(name, out var le);
            var hasRight = rightItems.TryGetValue(name, out var re);

            if (hasLeft && hasRight)
            {
                if (le!.IsDirectory && re!.IsDirectory)
                {
                    // Каталог есть в обоих — спускаемся рекурсивно
                    CompareDirs(le.FullPath, re!.FullPath, rel, opts, result, forced);
                    continue;
                }
                if (le!.IsDirectory != re!.IsDirectory)
                {
                    // Тип не совпадает (файл против каталога) — считаем отличающимся
                    result.Add(MakeItem(rel, le, re, SyncItemState.Differs));
                    continue;
                }
                // Оба файлы — сравниваем
                var state = FileState(le, re, opts);
                result.Add(MakeItem(rel, le, re, state));
            }
            else if (hasLeft)
            {
                AddOneSided(le!, right, name, rel, forced ?? SyncItemState.OnlyLeft, opts, result);
            }
            else
            {
                AddOneSided(re!, left, name, rel, forced ?? SyncItemState.OnlyRight, opts, result);
            }
        }
    }

    /// <summary>
    /// Добавляет элементы, существующие только с одной стороны.
    /// Каталоги рекурсивно обходятся: сначала добавляется запись самого
    /// каталога (для зеркала SYNC-01 — рекурсивного удаления; при копировании
    /// безвредна), затем его дети (пустой каталог — одна запись).
    /// </summary>
    private void AddOneSided(
        FileEntry existing, string oppositeRoot, string name, string rel,
        SyncItemState state, SyncCompareOptions opts, List<SyncDiffItem> result)
    {
        if (existing.IsDirectory)
        {
            // Запись самого каталога — приёмник сможет удалить его целиком (зеркало)
            result.Add(MakeItem(rel, existing, null, state));

            var children = List(existing.FullPath, opts.FilterMask);
            if (children.Count == 0) return;

            // Рекурсия: отсутствующая сторона даёт пустой список, все дети
            // наследуют состояние родителя (forced)
            CompareDirs(existing.FullPath, Path.Combine(oppositeRoot, name), rel, opts, result, state);
            return;
        }
        result.Add(MakeItem(rel, existing, null, state));
    }

    /// <summary>Состояние пары файлов: идентичны или отличаются.</summary>
    private SyncItemState FileState(FileEntry left, FileEntry right, SyncCompareOptions opts)
    {
        if (left.Size != right.Size) return SyncItemState.Differs;
        if (Math.Abs((left.Modified - right.Modified).TotalSeconds) > opts.TimeToleranceSeconds)
            return SyncItemState.Differs;
        if (opts.CompareContent && !ContentsEqual(left.FullPath, right.FullPath))
            return SyncItemState.Differs;
        return SyncItemState.Identical;
    }

    /// <summary>Сравнение содержимого файлов побайтово.</summary>
    private bool ContentsEqual(string leftPath, string rightPath)
    {
        try
        {
            var a = _fs.ReadAllBytes(leftPath);
            var b = _fs.ReadAllBytes(rightPath);
            return a.AsSpan().SequenceEqual(b);
        }
        catch (Exception)
        {
            // Не удалось прочитать — считаем отличающимися (безопасно для синхронизации)
            return false;
        }
    }

    /// <summary>Формирует запись сравнения по паре элементов (один может отсутствовать).</summary>
    private static SyncDiffItem MakeItem(string rel, FileEntry? left, FileEntry? right, SyncItemState state)
        => new()
        {
            RelativePath = rel,
            IsDirectory = (left ?? right)!.IsDirectory,
            State = state,
            LeftSize = left?.Size ?? 0,
            RightSize = right?.Size ?? 0,
            LeftModified = left?.Modified ?? default,
            RightModified = right?.Modified ?? default,
        };

    /// <summary>Список элементов каталога по имени (скрытые учитываются).</summary>
    private Dictionary<string, FileEntry> List(string dir, string? mask)
    {
        var result = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        // Отсутствующая сторона (рекурсия по «односторонним» каталогам) — пустой список
        if (!_fs.Exists(dir) || !_fs.IsDirectory(dir)) return result;
        foreach (var e in _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true)))
        {
            if (e.IsParent) continue;
            if (mask is not null && !System.IO.Enumeration.FileSystemName
                    .MatchesSimpleExpression(mask, e.Name, ignoreCase: true))
                continue;
            result[e.Name] = e;
        }
        return result;
    }
}