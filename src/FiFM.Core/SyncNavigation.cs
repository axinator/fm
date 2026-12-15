namespace FiFM.Core;

/// <summary>
/// Синхронная навигация панелей (PNL-09): при переходе в каталог одной панели
/// вторая либо зеркалит переход (тот же путь, если ФС/корень совпадают),
/// либо повторяет относительную структуру («под»/«суб» от корня), либо
/// игнорируется. Логика чистая — принимаются два текущих пути и новый путь.
/// </summary>
public static class SyncNavigation
{
    /// <summary>Режим синхронизации навигации.</summary>
    public enum SyncNavMode
    {
        /// <summary>Выключено: вторая панель остаётся где есть.</summary>
        Off,
        /// <summary>Зеркало: вторая панель переходит в тот же путь.</summary>
        Mirror,
        /// <summary>Относительный: повторяется «хвост» пути от общего корня.</summary>
        Relative,
    }

    /// <summary>
    /// Возвращает путь для второй панели после перехода первой в <paramref name="newPath"/>,
    /// либо null, если переходить некуда.
    /// </summary>
    /// <param name="mode">Режим синхронизации.</param>
    /// <param name="oldPath">Прежний путь активной панели.</param>
    /// <param name="newPath">Новый путь активной панели.</param>
    /// <param name="otherPath">Текущий путь второй панели.</param>
    public static string? Resolve(SyncNavMode mode, string oldPath, string newPath, string otherPath)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        ArgumentNullException.ThrowIfNull(newPath);
        ArgumentNullException.ThrowIfNull(otherPath);

        if (mode == SyncNavMode.Off) return null;
        if (string.Equals(newPath, oldPath, StringComparison.Ordinal)) return null;

        if (mode == SyncNavMode.Mirror) return newPath;

        // Relative: «хвост» перехода (сегменты newPath после общего префикса со старым путём).
        var oldNorm = Normalize(oldPath);
        var newNorm = Normalize(newPath);
        var tail = TailAfterCommonPrefix(oldNorm, newNorm);
        if (tail.Count == 0) return null;

        var otherNorm = Normalize(otherPath);
        // Хвост присоединяем к корню второй панели (её первый сегмент),
        // сохраняя ведущий слэш, если исходный путь абсолютный.
        var root = RootSegments(otherNorm);
        var joined = string.Join('/', root.Concat(tail).ToArray());
        if (otherPath.StartsWith('/') && joined.Length > 0) joined = "/" + joined;
        return joined;
    }

    private static List<string> TailAfterCommonPrefix(List<string> oldSegments, List<string> newSegments)
    {
        // Общий префикс у старого и нового путей — «база»; хвост = сегменты нового после префикса.
        var common = 0;
        while (common < oldSegments.Count && common < newSegments.Count && oldSegments[common] == newSegments[common]) common++;
        return newSegments.Skip(common).ToList();
    }

    private static List<string> Normalize(string path) =>
        path.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries).ToList();

    private static List<string> RootSegments(List<string> segments) =>
        segments.Count > 0 ? [segments[0]] : [];
}