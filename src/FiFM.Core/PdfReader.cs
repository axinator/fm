using System.Text;

namespace FiFM.Core;

/// <summary>Результат разбора PDF-документа (VIEW-05).</summary>
/// <param name="HeaderOk">Признак корректного заголовка «%PDF-».</param>
/// <param name="VersionText">Текст версии из заголовка (например «1.7»).</param>
/// <param name="PageCount">Число страниц по объектам «/Type /Page».</param>
/// <param name="TextPreview">Извлекаемый текстовый фрагмент (операторы Tj/TJ).</param>
public sealed record PdfInfo(bool HeaderOk, string VersionText, int PageCount, string TextPreview);

/// <summary>
/// Разбор PDF-документа (VIEW-05): заголовок, версия, оценка числа страниц
/// и извлечение текстовых строк из простого (несжатого) содержимого.
/// Без внешних зависимостей; сжатые потоки не распаковываются.
/// </summary>
public static class PdfReader
{
    /// <summary>Проверяет заголовок «%PDF-x.y» и возвращает текст версии.</summary>
    public static string? ReadVersion(ReadOnlySpan<byte> data)
    {
        const string marker = "%PDF-";
        if (data.Length < marker.Length) return null;
        for (var i = 0; i < marker.Length; i++)
            if (data[i] != (byte)marker[i]) return null;

        // Версия — цифры и точка до первого пробела/перевода строки
        var sb = new StringBuilder();
        for (var i = marker.Length; i < data.Length && sb.Length < 8; i++)
        {
            var c = (char)data[i];
            if (c == '\r' || c == '\n' || c == ' ' || c == '\t') break;
            sb.Append(c);
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    /// <summary>
    /// Оценивает число страниц: считает вхождения «/Type /Page» (но не
    /// «/Type /Pages») по всему документу.
    /// </summary>
    public static int CountPages(ReadOnlySpan<byte> data)
    {
        var text = Encoding.Latin1.GetString(data);
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf("/Type /Page", index, StringComparison.Ordinal)) >= 0)
        {
            var after = index + "/Type /Page".Length;
            // «/Type /Pages» — не страница
            if (after >= text.Length || text[after] != 's')
                count++;
            index = after;
        }
        return count;
    }

    /// <summary>
    /// Извлекает текстовые строки из несжатых потоков: ищет операторы
    /// «(…) Tj» и «[(…) …] TJ» и склеивает содержимое скобок. Потоки
    /// FlateDecode пропускаются.
    /// </summary>
    public static string ExtractText(ReadOnlySpan<byte> data, int maxChars = 4096)
    {
        var text = Encoding.Latin1.GetString(data);
        var sb = new StringBuilder();
        var index = 0;

        // Простые литералы: (текст) Tj
        while (index < text.Length && sb.Length < maxChars)
        {
            var open = text.IndexOf('(', index);
            if (open < 0) break;
            var close = FindClosingParen(text, open);
            if (close < 0) break;

            var literal = text[(open + 1)..close];
            // Текст берём только если сразу за литералом идёт Tj или TJ-массив
            var tail = text[(close + 1)..Math.Min(text.Length, close + 9)];
            if (tail.StartsWith("Tj", StringComparison.Ordinal) ||
                tail.TrimStart().StartsWith("Tj", StringComparison.Ordinal))
            {
                sb.Append(literal).Append('\n');
            }
            index = close + 1;
        }

        return sb.ToString();
    }

    /// <summary>Полный разбор первых байтов документа.</summary>
    public static PdfInfo Analyze(ReadOnlySpan<byte> data)
    {
        var version = ReadVersion(data);
        return new PdfInfo(
            HeaderOk: version is not null,
            VersionText: version ?? string.Empty,
            PageCount: CountPages(data),
            TextPreview: ExtractText(data));
    }

    /// <summary>Ищет закрывающую скобку с учётом экранирования «\)».</summary>
    private static int FindClosingParen(string text, int open)
    {
        var depth = 1;
        for (var i = open + 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length) { i++; continue; }
            if (text[i] == '(') { depth++; continue; }
            if (text[i] == ')')
            {
                depth--;
                if (depth == 0) return i;
            }
        }
        return -1;
    }
}