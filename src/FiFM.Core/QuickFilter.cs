using System.Text;

namespace FiFM.Core;

/// <summary>
/// Быстрый фильтр по имени (PNL-11). В отличие от масок фильтра панели
/// (DirectoryListOptions.FilterMask, одна маска для ФС), быстрый фильтр
/// работает поверх уже полученного списка: несколько слов, разделённых
/// пробелом, слово с префиксом «-» исключает совпадения. Поиск регистронезависимый.
/// </summary>
public static class QuickFilter
{
    /// <summary>Разделитель слов в строке быстрого фильтра.</summary>
    public const char WordSeparator = ' ';

    /// <summary>Префикс исключения слова.</summary>
    public const char ExcludePrefix = '-';

    /// <summary>Фильтрует записи по строке быстрого фильтра; пустая строка — без фильтра.</summary>
    public static IReadOnlyList<FileEntry> Apply(IEnumerable<FileEntry> entries, string query)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (string.IsNullOrWhiteSpace(query))
            return entries.Where(e => !e.IsParent).ToList();

        var (include, exclude) = Parse(query);
        var result = new List<FileEntry>();
        foreach (var entry in entries)
        {
            if (entry.IsParent) continue;
            if (!MatchesAny(entry.Name, include)) continue;
            // Пустой список исключений не отбрасывает ничего (MatchesAny для пустого списка — true).
            if (exclude.Length > 0 && MatchesAny(entry.Name, exclude)) continue;
            result.Add(entry);
        }
        return result;
    }

    /// <summary>Разбирает строку фильтра: include-слова и exclude-слова (без префикса).</summary>
    public static (string[] Include, string[] Exclude) Parse(string query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var include = new List<string>();
        var exclude = new List<string>();
        foreach (var word in query.Split(WordSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (word.Length > 1 && word[0] == ExcludePrefix)
                exclude.Add(word[1..]);
            else
                include.Add(word);
        }
        return (include.ToArray(), exclude.ToArray());
    }

    /// <summary>Проверяет имя на совпадение хотя бы с одним словом (подстрока, регистронезависимо).</summary>
    public static bool MatchesAny(string name, IReadOnlyList<string> words)
    {
        if (words.Count == 0) return true;
        foreach (var word in words)
        {
            if (name.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>Человекочитаемое описание быстрого фильтра для статусной строки.</summary>
    public static string Describe(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return "быстрый фильтр выключен";
        var (include, exclude) = Parse(query);
        var sb = new StringBuilder("быстрый фильтр: ");
        sb.Append(string.Join(" + ", include));
        if (exclude.Length > 0)
            sb.Append(" без ").Append(string.Join(" + ", exclude));
        return sb.ToString();
    }
}