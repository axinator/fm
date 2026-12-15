namespace FiFM.Core;

/// <summary>
/// Фильтр копирования/перемещения (OPS-12): маска включения и маска исключений
/// в стиле «Выделение по маске» Total Commander. Маски сопоставляются через
/// <see cref="MaskMatcher"/> (поддержка * и ?). Исключённый каталог пропускается
/// целиком вместе с поддеревом.
/// </summary>
/// <param name="IncludeMask">Маска включения (null или пусто — все элементы).</param>
/// <param name="ExcludeMask">Маска исключений (null или пусто — ничего не исключается).</param>
public sealed record TransferFilter(string? IncludeMask = null, string? ExcludeMask = null)
{
    /// <summary>Пустой фильтр: принимает все элементы.</summary>
    public static TransferFilter None { get; } = new();

    /// <summary>Есть ли у фильтра хоть одна маска.</summary>
    public bool HasMasks => !string.IsNullOrWhiteSpace(IncludeMask) || !string.IsNullOrWhiteSpace(ExcludeMask);

    /// <summary>Проверяет, проходит ли элемент по маскам.</summary>
    /// <param name="name">Имя файла или каталога.</param>
    /// <param name="isDirectory">Признак каталога (для будущего расширения).</param>
    public bool Accept(string name, bool isDirectory = false)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!string.IsNullOrWhiteSpace(IncludeMask) && !MaskMatcher.Matches(IncludeMask, name))
            return false;
        if (!string.IsNullOrWhiteSpace(ExcludeMask) && MaskMatcher.Matches(ExcludeMask, name))
            return false;
        return true;
    }

    /// <summary>Отбирает элементы списка, проходящие фильтр.</summary>
    public IReadOnlyList<FileEntry> Filter(IReadOnlyList<FileEntry> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (!HasMasks) return items;
        return items.Where(e => Accept(e.Name, e.IsDirectory)).ToList();
    }

    /// <summary>Отбирает имена из списка, проходящие фильтр.</summary>
    public IReadOnlyList<string> FilterNames(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (!HasMasks) return names;
        return names.Where(n => Accept(n)).ToList();
    }
}