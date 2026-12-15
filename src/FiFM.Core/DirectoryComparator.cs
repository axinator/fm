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
    string? FilterMask = null)
{
    /// <summary>
    /// Явный конструктор без параметров: значения по умолчанию позиционного
    /// конструктора не подставляются при вызове <c>new SyncCompareOptions()</c>,
    /// поэтому задаём их здесь (CompareContent=false, допуск 2 секунды, без фильтра).
    /// </summary>
    public SyncCompareOptions() : this(false, 2, null)
    {
    }
}

/// <summary>
/// Сравнение двух каталогов (аналог TC Sync dirs): по имена, размерам,
/// времени изменения и (опционально) содержимому файлов.
/// </summary>
public sealed class DirectoryComparator
{
    /// <summary>ФС левого каталога (SYNC-04: может отличаться от правой).</summary>
    private readonly IFileSystem _leftFs;

    /// <summary>ФС правого каталога (SYNC-04: может отличаться от левой).</summary>
    private readonly IFileSystem _rightFs;

    /// <summary>Создаёт компаратор для двух каталогов одной ФС.</summary>
    public DirectoryComparator(IFileSystem fs) : this(fs, fs) { }

    /// <summary>
    /// Создает компаратор для двух каталогов на разных ФС (SYNC-04):
    /// левый/правый каталог обслуживаются своими файловыми системами
    /// (локальная ↔ удалённая, удалённая ↔ удалённая).
    /// </summary>
    public DirectoryComparator(IFileSystem leftFs, IFileSystem rightFs)
    {
        _leftFs = leftFs;
        _rightFs = rightFs;
    }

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

    /// <summary>Рекурсивное сравнение содержимого двух каталогов
    /// (левый каталог — на _leftFs, правый — на _rightFs).</summary>
    private void CompareDirs(string left, string right, string prefix, SyncCompareOptions opts, List<SyncDiffItem> result)
    {
        var leftItems = List(left, opts.FilterMask, _leftFs);
        var rightItems = List(right, opts.FilterMask, _rightFs);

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
                    CompareDirs(le.FullPath, re!.FullPath, rel, opts, result);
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
                AddOneSided(le!, _leftFs, name, rel, SyncItemState.OnlyLeft, opts, result);
            }
            else
            {
                AddOneSided(re!, _rightFs, name, rel, SyncItemState.OnlyRight, opts, result);
            }
        }
    }

    /// <summary>
    /// Добавляет элементы, существующие только с одной стороны.
    /// Каталоги рекурсивно обходятся на своей ФС: сначала добавляется запись
    /// самого каталога (для зеркала SYNC-01 — рекурсивного удаления; при
    /// копировании безвредна), затем его дети (пустой каталог — одна запись).
    /// Состояние детей наследуется от родителя (иначе дети OnlyRight-каталога
    /// ошибочно получали бы OnlyLeft).
    /// </summary>
    private void AddOneSided(
        FileEntry existing, IFileSystem existingFs, string name, string rel,
        SyncItemState state, SyncCompareOptions opts, List<SyncDiffItem> result)
    {
        if (existing.IsDirectory)
        {
            // Запись самого каталога — приёмник сможет удалить его целиком (зеркало)
            result.Add(MakeItem(rel, existing, null, state));
            WalkOneSided(existing.FullPath, existingFs, rel, state, opts, result);
            return;
        }
        result.Add(MakeItem(rel, existing, null, state));
    }

    /// <summary>
    /// Рекурсивно обходит односторонний каталог на его ФС: каждый элемент
    /// получает состояние <paramref name="state"/> (вторая сторона пуста).
    /// </summary>
    private void WalkOneSided(
        string dir, IFileSystem fs, string prefix,
        SyncItemState state, SyncCompareOptions opts, List<SyncDiffItem> result)
    {
        foreach (var (name, e) in List(dir, opts.FilterMask, fs))
        {
            var rel = prefix.Length == 0 ? name : prefix + "/" + name;
            result.Add(MakeItem(rel, e, null, state));
            if (e.IsDirectory)
                WalkOneSided(e.FullPath, fs, rel, state, opts, result);
        }
    }

    /// <summary>Состояние пары файлов: идентичны или отличаются.</summary>
    private SyncItemState FileState(FileEntry left, FileEntry right, SyncCompareOptions opts)
    {
        if (left.Size != right.Size) return SyncItemState.Differs;
        // SYNC-02: при сравнении по содержимому время не учитывается —
        // содержимое решает (идентичный текст с другим временем = Identical).
        if (opts.CompareContent)
            return ContentsEqual(left.FullPath, right.FullPath)
                ? SyncItemState.Identical
                : SyncItemState.Differs;
        if (Math.Abs((left.Modified - right.Modified).TotalSeconds) > opts.TimeToleranceSeconds)
            return SyncItemState.Differs;
        return SyncItemState.Identical;
    }

    /// <summary>
    /// Сравнение содержимого файлов потоково (SYNC-02: чанками 64 КБ, без
    /// загрузки файла целиком; каждая сторона — своей ФС).
    /// </summary>
    private bool ContentsEqual(string leftPath, string rightPath)
    {
        try
        {
            return FileDiff.DiffFilesBinary(_leftFs, leftPath, _rightFs, rightPath).Identical;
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
    private Dictionary<string, FileEntry> List(string dir, string? mask, IFileSystem fs)
    {
        var result = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        // Отсутствующая сторона (рекурсия по «односторонним» каталогам) — пустой список
        if (!fs.Exists(dir) || !fs.IsDirectory(dir)) return result;
        foreach (var e in fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true)))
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