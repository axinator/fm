namespace FiFM.Core;

/// <summary>
/// Навигация просмотрщика по списку файлов (VIEW-08): переход к следующему
/// и предыдущему элементу относительно текущего, с зацикливанием.
/// </summary>
public static class ViewerNavigator
{
    /// <summary>
    /// Индекс следующего элемента (с зацикливанием через начало); пустой
    /// список — −1.
    /// </summary>
    public static int Next(IReadOnlyList<string> paths, string current)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) return -1;
        var index = IndexOf(paths, current);
        if (index < 0) return -1;
        return (index + 1) % paths.Count;
    }

    /// <summary>
    /// Индекс предыдущего элемента (с зацикливанием через конец); пустой
    /// список — −1.
    /// </summary>
    public static int Previous(IReadOnlyList<string> paths, string current)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0) return -1;
        var index = IndexOf(paths, current);
        if (index < 0) return -1;
        return (index - 1 + paths.Count) % paths.Count;
    }

    /// <summary>Ищет индекс элемента (ordinal-сравнение); нет — −1.</summary>
    private static int IndexOf(IReadOnlyList<string> paths, string current)
    {
        for (var i = 0; i < paths.Count; i++)
            if (string.Equals(paths[i], current, StringComparison.Ordinal))
                return i;
        return -1;
    }
}