namespace FiFM.Core;

/// <summary>
/// Форматы переноса элементов во внешние приложения (OS-02, этап 25):
/// стандартные payload-строки, которые понимают Accept-приёмники
/// (браузеры, почтовые клиенты, терминалы).
/// Собственный формат FiFMPathsFormat остаётся для переноса между
/// панелями FiFM; сюда добавляются общесистемные форматы.
/// </summary>
public static class ExternalDragData
{
    /// <summary>Имя формата «text/uri-list» (RFC 2483) в DataTransfer.</summary>
    public const string UriListFormat = "text/uri-list";

    /// <summary>Строит содержимое «text/uri-list»: по строке file-URI на путь.</summary>
    /// <remarks>
    /// Формат по RFC 2483: строки разделяются CRLF, завершается CRLF,
    /// строка «#…» — комментарий (используется для заголовка).
    /// </remarks>
    public static string BuildUriList(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var lines = new List<string> { "# FiFM" };
        foreach (var path in paths)
        {
            if (!string.IsNullOrEmpty(path))
                lines.Add(ToFileUri(path));
        }
        return string.Join("\r\n", lines) + "\r\n";
    }

    /// <summary>
    /// Строит простой текстовый payload (строки-пути через CRLF) —
    /// запасной формат для приёмников без поддержки uri-list.
    /// </summary>
    public static string BuildPlainText(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return string.Join("\r\n", paths.Where(p => !string.IsNullOrEmpty(p)));
    }

    /// <summary>Преобразует путь в file-URI с процентным кодированием (RFC 3986).</summary>
    /// <remarks>
    /// Разделители нормализуются в «/»; для диска Windows «C:\путь»
    /// получается «file:///C:/путь»; символы вне разрешённого набора
    /// (пробел, юникод, скобки и т.п.) кодируются в %XX.
    /// </remarks>
    public static string ToFileUri(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        var sb = new System.Text.StringBuilder(path.Length + 16);
        foreach (var ch in path)
        {
            // Разделители Windows нормализуем в POSIX
            if (ch == '\\')
            {
                sb.Append('/');
            }
            else if (IsUriSafe(ch))
            {
                sb.Append(ch);
            }
            else
            {
                // Небезопасные символы кодируем посимвольно (UTF-8, %XX)
                foreach (var b in System.Text.Encoding.UTF8.GetBytes(ch.ToString()))
                    sb.Append('%').Append(b.ToString("X2"));
            }
        }

        var uri = sb.ToString();
        // Абсолютный путь с диском/UNC: добавляем ведущий «/» (file:///C:/… и file://server/share/…)
        if (!uri.StartsWith('/'))
            uri = "/" + uri;
        return "file://" + uri;
    }

    /// <summary>Символ, допустимый в file-URI без кодирования (RFC 3986, unreserved + разделители).</summary>
    private static bool IsUriSafe(char ch) =>
        ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9'
            or '-' or '_' or '.' or '~'   // unreserved
            or '/' or ':' or '@' or '!'   // scheme/authority/путь
            or '$' or '&' or '\'' or '(' or ')' or '*' or '+' or ',' or ';' or '=';
}
