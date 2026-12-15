namespace FiFM.Core;

/// <summary>
/// Разобранные аргументы командной строки (CMD-08): пути для открытия
/// и служебные ключи. Ключи: <c>--help</c>/<c>-?</c>/<c>/?</c> — справка,
/// <c>--version</c> — версия. Нераспознанные ключи (начинаются с «-»)
/// попадают в <see cref="Errors"/>; всё остальное — пути.
/// </summary>
public sealed record CliOptions
{
    /// <summary>Пути для открытия в панелях (в порядке аргументов).</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>Запрошена справка.</summary>
    public bool Help { get; init; }

    /// <summary>Запрошен вывод версии.</summary>
    public bool Version { get; init; }

    /// <summary>Запрошен портативный режим (конфиг рядом с exe, OS-05).</summary>
    public bool Portable { get; init; }

    /// <summary>Нераспознанные ключи (диагностика).</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];

    /// <summary>Разбирает аргументы командной строки.</summary>
    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);

        var paths = new List<string>();
        var errors = new List<string>();
        var help = false;
        var version = false;
        var portable = false;

        foreach (var raw in args)
        {
            var arg = raw.Trim();
            if (arg.Length == 0) continue;

            if (arg is "--help" or "-?" or "/?") { help = true; continue; }
            if (arg is "--version") { version = true; continue; }
            if (arg is "--portable") { portable = true; continue; }

            // Ключи: только «-префикс» («/» — начало пути в Unix); «-» alone — путь
            if (arg.StartsWith('-', StringComparison.Ordinal) && arg.Length > 1)
            {
                errors.Add(arg);
                continue;
            }

            paths.Add(arg);
        }

        return new CliOptions
        {
            Paths = paths,
            Help = help,
            Version = version,
            Portable = portable,
            Errors = errors,
        };
    }
}