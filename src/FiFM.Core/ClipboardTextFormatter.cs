namespace FiFM.Core;

/// <summary>Формат текста для копирования в системный буфер обмена (OPS-11).</summary>
public enum ClipboardTextFormat
{
    /// <summary>Полные пути (по одному на строку).</summary>
    FullPaths,
    /// <summary>Имена файлов/каталогов без пути (по одному на строке).</summary>
    Names,
    /// <summary>Имена с расширением в кавычках (для вставки в командные оболочки).</summary>
    QuotedNames,
    /// <summary>Полные пути в кавычках (для командных оболочек и проводника).</summary>
    QuotedPaths,
}

/// <summary>
/// Форматирование путей и имён для копирования в системный буфер обмена (OPS-11).
/// Разделитель строк — <see cref="Environment.NewLine"/>; кавычки — двойные,
/// экранируются удвоением (стиль Windows/CommandLineToArgvW).
/// </summary>
public static class ClipboardTextFormatter
{
    /// <summary>Форматирует список путей/имён в текст буфера обмена.</summary>
    public static string Format(IEnumerable<string> paths, ClipboardTextFormat format)
    {
        ArgumentNullException.ThrowIfNull(paths);

        var items = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .Select(p => format switch
            {
                ClipboardTextFormat.FullPaths => p,
                ClipboardTextFormat.Names => ExtractName(p),
                ClipboardTextFormat.QuotedNames => Quote(ExtractName(p)),
                ClipboardTextFormat.QuotedPaths => Quote(p),
                _ => p,
            })
            .ToList();

        return string.Join(Environment.NewLine, items);
    }

    /// <summary>Извлекает имя из пути (учитывает '/' и '\').</summary>
    public static string ExtractName(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var trimmed = path.TrimEnd('/', '\\');
        if (trimmed.Length == 0) return path.Trim(); // корень: '/' или '\'
        var idx = trimmed.LastIndexOfAny(['/', '\\']);
        return idx >= 0 && idx < trimmed.Length - 1 ? trimmed[(idx + 1)..] : trimmed;
    }

    /// <summary>Заключает текст в двойные кавычки, экранируя внутренние удвоением.</summary>
    public static string Quote(string text) => "\"" + text.Replace("\"", "\"\"") + "\"";
}