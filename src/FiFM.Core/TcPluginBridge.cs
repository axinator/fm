namespace FiFM.Core;

/// <summary>
/// Решение по мосту к плагинам Total Commander (PLUG-04): детекция
/// каталога TC и списка его плагинов (wcx/wlx/wdx). Собственное
/// выполнение бинарных плагинов TC не поддерживается — см.
/// <see cref="Decision"/>.
/// </summary>
public static class TcPluginBridge
{
    /// <summary>Типы плагинов Total Commander, которые обнаруживаются.</summary>
    public static readonly string[] KnownExtensions = ["*.wcx", "*.wlx", "*.wdx", "*.wgx", "*.wfq"];

    /// <summary>Типичные каталоги установки TC (относительно корня диска C:).</summary>
    public static readonly string[] CommonDirectories =
    [
        "/c/totalcmd",
        "/c/programs/totalcmd",
        "/c/programs/totalcommander",
        "/c/tools/totalcmd",
        "/c/tc",
    ];

    /// <summary>
    /// Решение о совместимости: мост к бинарным плагинам TC (wcx/wlx/wdx —
    /// нативные DLL с ANSI-интерфейсом и другой моделью событий) отложен —
    /// FiFM использует собственные managed-плагины (этап 16/26). Обнаружение
    /// каталога TC и его плагинов реализовано для диагностики и миграции.
    /// </summary>
    public static string Decision =>
        "Мост к плагинам TC отложен: FiFM использует собственные managed-плагины (IFiFMPlugin); " +
        "обнаружение плагинов TC доступно для диагностики и конверсии списков.";

    /// <summary>
    /// Ищет каталог установки TC в типичных расположениях.
    /// Возвращает путь или null, если TC не найден.
    /// </summary>
    public static string? DetectDirectory(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        foreach (var dir in CommonDirectories)
        {
            if (fs.Exists(dir) && fs.GetFileInfo(dir) is { IsDirectory: true })
                return dir;
        }
        return null;
    }

    /// <summary>Список файлов плагинов TC в указанном каталоге (имена, сортировка).</summary>
    public static IReadOnlyList<string> ListPlugins(IFileSystem fs, string tcDirectory)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentException.ThrowIfNullOrEmpty(tcDirectory);
        if (!fs.Exists(tcDirectory)) return [];
        var names = new List<string>();
        foreach (var mask in KnownExtensions)
        {
            foreach (var entry in fs.ListDirectory(tcDirectory, new DirectoryListOptions(ShowHidden: false, FilterMask: mask)))
            {
                if (!entry.IsDirectory) names.Add(entry.Name);
            }
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }
}
