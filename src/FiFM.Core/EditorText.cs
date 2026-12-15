using System.Text;

namespace FiFM.Core;

/// <summary>
/// Функции текстового редактора (EDIT-01, «Редактор 2.0»): поиск подстроки
/// с учётом регистра, пересчёт позиции ввода в строку/столбец и нумерация
/// строк. Чистые функции над строкой — без зависимостей от UI.
/// </summary>
public static class EditorText
{
    /// <summary>
    /// Ищет <paramref name="needle"/> в <paramref name="text"/>, начиная с
    /// позиции <paramref name="start"/>; возвращает индекс вхождения или -1.
    /// Пустая искомая строка не ищется (-1).
    /// </summary>
    public static int Find(string text, string needle, int start = 0, bool caseSensitive = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(needle);
        if (needle.Length == 0) return -1;
        if (start < 0) start = 0;
        if (start >= text.Length) return -1;
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return text.IndexOf(needle, start, comparison);
    }

    /// <summary>Возвращает все индексы вхождений (без пересечений, слева направо).</summary>
    public static IReadOnlyList<int> FindAll(string text, string needle, bool caseSensitive = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(needle);
        var result = new List<int>();
        if (needle.Length == 0) return result;
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var position = 0;
        while (position < text.Length)
        {
            var index = text.IndexOf(needle, position, comparison);
            if (index < 0) break;
            result.Add(index);
            position = index + needle.Length;
        }
        return result;
    }

    /// <summary>
    /// Пересчитывает индекс позиции ввода в номер строки и столбца (оба с 1);
    /// переводы строк «\n» и «\r\n» учитываются одинаково.
    /// </summary>
    public static (int Line, int Column) GetLineColumn(string text, int caret)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (caret < 0) caret = 0;
        if (caret > text.Length) caret = text.Length;
        var line = 1;
        var column = 1;
        for (var i = 0; i < caret; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                column = 1;
            }
            else if (text[i] != '\r')
            {
                column++;
            }
        }
        return (line, column);
    }

    /// <summary>
    /// Формирует нумерацию строк: «1 | первая», «2 | вторая» — для отображения
    /// слева от текста редактора.
    /// </summary>
    public static string FormatLineNumbers(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Split('\n');
        var builder = new StringBuilder();
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0) builder.Append('\n');
            builder.Append(lines[i].TrimEnd('\r')).Append(" | ");
        }
        return builder.ToString();
    }
}