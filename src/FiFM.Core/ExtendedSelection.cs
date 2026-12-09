namespace FiFM.Core;

/// <summary>
/// Расширенное выделение (PNL-10, этап 22): диапазон по Shift, переключение
/// по Ctrl/Пробелу. Логика на путях — покрыта модульными тестами; UI применяет
/// результат через <c>ISelectionModel</c> списка.
/// </summary>
public static class ExtendedSelection
{
    /// <summary>
    /// Заменяет выделение диапазоном [from..to] включительно (порядок границ
    /// произвольный, индексы зажимаются в [0, paths.Count-1]).
    /// </summary>
    public static void ApplyRange(HashSet<string> selected, IReadOnlyList<string> paths, int from, int to)
    {
        selected.Clear();
        if (paths.Count == 0) return;
        var lo = ClampIndex(Math.Min(from, to), paths.Count);
        var hi = ClampIndex(Math.Max(from, to), paths.Count);
        for (var i = lo; i <= hi; i++)
            selected.Add(paths[i]);
    }

    /// <summary>Переключает выделение элемента (Ctrl+клик / Пробел).</summary>
    public static void Toggle(HashSet<string> selected, string path)
    {
        if (!selected.Remove(path))
            selected.Add(path);
    }

    /// <summary>Индекс якоря в списке; -1 если элемент не найден.</summary>
    public static int AnchorIndex(IReadOnlyList<string> paths, string? path)
    {
        if (path is null) return -1;
        for (var i = 0; i < paths.Count; i++)
            if (paths[i] == path)
                return i;
        return -1;
    }

    /// <summary>Зажимает индекс в границы [0, count-1] (для пустого списка — 0).</summary>
    public static int ClampIndex(int index, int count) => Math.Clamp(index, 0, Math.Max(count - 1, 0));
}