using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>Тип элемента, к которому применяется правило подсветки.</summary>
public enum HighlightTarget
{
    /// <summary>И файлы, и каталоги.</summary>
    All,

    /// <summary>Только файлы.</summary>
    Files,

    /// <summary>Только каталоги.</summary>
    Directories,
}

/// <summary>
/// Правило подсветки имени файла в стиле TC/MC «Filehighlight»:
/// маска имени и/или регулярное выражение, фильтр типа, цвет текста.
/// </summary>
public sealed class HighlightRule
{
    /// <summary>Маска имени (звёздочка/вопрос); пустая — маска не используется.</summary>
    public string Pattern { get; set; } = string.Empty;

    /// <summary>Регулярное выражение по имени; пустое — не используется.</summary>
    [JsonPropertyName("regex")]
    public string RegexPattern { get; set; } = string.Empty;

    /// <summary>Тип элемента, к которому применяется правило.</summary>
    public HighlightTarget Target { get; set; } = HighlightTarget.All;

    /// <summary>Цвет текста в формате #RRGGBB; пустой — цвет не задан.</summary>
    public string Color { get; set; } = string.Empty;

    /// <summary>Глубокая копия правила (для редактирования и конфигурации).</summary>
    public HighlightRule Clone() => new()
    {
        Pattern = Pattern,
        RegexPattern = RegexPattern,
        Target = Target,
        Color = Color,
    };

    /// <summary>
    /// Проверяет, соответствует ли элемент правилу.
    /// Срабатывает, если задано хотя бы одно условие (маска или regex) и совпало оно.
    /// </summary>
    public bool Matches(FileEntry entry)
    {
        // Фильтр по типу элемента
        if (Target == HighlightTarget.Files && entry.IsDirectory) return false;
        if (Target == HighlightTarget.Directories && !entry.IsDirectory) return false;

        var hasCondition = false;

        // Маска имени: сравнение без учёта регистра, как в файловых масках ОС
        if (!string.IsNullOrEmpty(Pattern))
        {
            hasCondition = true;
            var mask = Pattern.Trim();
            var ok = !entry.IsParent && MaskMatcher.Matches(mask, entry.Name);
            if (!ok) return false;
        }

        // Регулярное выражение по имени
        if (!string.IsNullOrEmpty(RegexPattern))
        {
            hasCondition = true;
            try
            {
                if (!Regex.IsMatch(entry.Name, RegexPattern)) return false;
            }
            catch (ArgumentException)
            {
                // Неверное регулярное выражение — правило считается несработавшим
                return false;
            }
        }

        // Правило без условий ни к чему не применяется
        return hasCondition;
    }
}

/// <summary>Оценка подсветки элементов по набору правил.</summary>
public static class HighlightEvaluator
{
    /// <summary>
    /// Возвращает цвет (#RRGGBB) для элемента по первым подошедшим правилам
    /// (правила проверяются в порядке списка); null — без подсветки.
    /// </summary>
    public static string? GetColor(FileEntry entry, IReadOnlyList<HighlightRule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Matches(entry) && !string.IsNullOrWhiteSpace(rule.Color))
                return rule.Color.Trim();
        }
        return null;
    }
}

/// <summary>Сопоставление имени файла с маской (* и ?) без учёта регистра.</summary>
public static class MaskMatcher
{
    /// <summary>Проверяет имя файла на соответствие маске (без учёта регистра).</summary>
    public static bool Matches(string mask, string name)
    {
        // Маска транслируется в регулярное выражение: * → .*, ? → .
        var sb = new StringBuilder("^");
        foreach (var ch in mask)
        {
            switch (ch)
            {
                case '*': sb.Append(".*"); break;
                case '?': sb.Append('.'); break;
                default:
                    sb.Append(Regex.Escape(ch.ToString()));
                    break;
            }
        }
        sb.Append('$');
        try
        {
            return Regex.IsMatch(name, sb.ToString(), RegexOptions.IgnoreCase);
        }
        catch (ArgumentException)
        {
            // Неверно собранное выражение — маска не сработала
            return false;
        }
    }
}