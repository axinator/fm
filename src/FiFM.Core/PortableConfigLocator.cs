namespace FiFM.Core;

/// <summary>
/// Портативный режим и размещение конфигурации (OS-05): если рядом с
/// исполняемым файлом лежит маркер <c>portable.txt</c> (или передан
/// ключ <c>--portable</c>), конфигурация хранится в каталоге <c>config</c>
/// рядом с приложением; иначе — в %APPDATA%\FiFM (или ~/.config/fifm).
/// </summary>
public sealed class PortableConfigLocator
{
    /// <summary>Имя файла-маркера портативного режима.</summary>
    public const string MarkerFileName = "portable.txt";

    /// <summary>Ключ командной строки, включющий портативный режим.</summary>
    public const string PortableFlag = "--portable";

    /// <summary>Имя каталога конфигурации в портативном режиме.</summary>
    public const string PortableDirName = "config";

    /// <summary>Результат определения размещения конфигурации.</summary>
    /// <param name="Portable">Включён ли портативный режим.</param>
    /// <param name="ConfigDirectory">Каталог конфигурации.</param>
    public sealed record Resolution(bool Portable, string ConfigDirectory);

    /// <summary>Проверяет наличие маркера портативного режима рядом с exe.</summary>
    public static bool HasMarker(string exeDirectory) =>
        File.Exists(Path.Combine(exeDirectory, MarkerFileName));

    /// <summary>
    /// Определяет размещение конфигурации.
    /// Портативный режим включён, если передан ключ <see cref="PortableFlag"/>
    /// или найден маркер <see cref="MarkerFileName"/> в каталоге приложения.
    /// </summary>
    /// <param name="args">Аргументы командной строки (для поиска ключа).</param>
    /// <param name="exeDirectory">Каталог исполняемого файла.</param>
    /// <param name="defaultDirectory">Каталог по умолчанию (AppData и т. п.).</param>
    public static Resolution Resolve(IReadOnlyList<string>? args, string exeDirectory, string defaultDirectory)
    {
        ArgumentNullException.ThrowIfNull(exeDirectory);
        ArgumentException.ThrowIfNullOrEmpty(defaultDirectory);

        var flagGiven = args?.Any(a => string.Equals(a.Trim(), PortableFlag, StringComparison.Ordinal)) == true;
        var portable = flagGiven || HasMarker(exeDirectory);
        return portable
            ? new Resolution(true, Path.Combine(exeDirectory, PortableDirName))
            : new Resolution(false, defaultDirectory);
    }
}
