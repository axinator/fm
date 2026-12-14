using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>Один пункт плана массового переименования (Ctrl+M).</summary>
public sealed record RenamePlanItem(string OldPath, string OldName, string NewName);

/// <summary>
/// Правила поиска-и-замены в имени (META-05, токен {regexp}).
/// CaseSensitive — учитываться ли регистру при поиске;
/// UseRegex — искать по регулярному выражению, иначе по обычному подстрочнику.
/// </summary>
public sealed record SearchReplaceRule(
    string Search,
    string Replace,
    bool CaseSensitive = false,
    bool UseRegex = false)
{
    /// <summary>Пустое правило — ничего не менять.</summary>
    public bool IsEmpty => string.IsNullOrEmpty(Search);

    /// <summary>Применяет правило к одной строке; возвращает строку без изменений при пустом правиле.</summary>
    public string Apply(string input)
    {
        if (IsEmpty) return input;
        var opts = CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
        if (UseRegex)
        {
            try
            {
                return Regex.Replace(input, Search, Replace, opts);
            }
            catch (ArgumentException)
            {
                // Некорректное регулярное выражение — оставляем имя без изменений
                return input;
            }
        }
        // Обычный подстрочник: поиск дословный, в замене $ — литеральный
        var replace = Replace.Replace("$", "$$");
        return CaseSensitive
            ? input.Replace(Search, replace, StringComparison.Ordinal)
            : Regex.Replace(input, Regex.Escape(Search), replace, opts);
    }
}

/// <summary>
/// Режим счёта номера в токене {n}:
/// Forward — 1, 2, 3…; Reverse — N, N-1… (порядок зависит от позиции в шаблоне:
/// Reverse работает от конца списка файлов к началу).
/// </summary>
public enum NumberingMode
{
    Forward,
    Reverse,
}

/// <summary>
/// Настройки расширенного массового переименования (META-05):
/// токены {n}, {name}, {ext}, {y}, {m}, {d}, {y4}, {ext2} (расширение без первой точки),
/// правила поиска-и-замены (Search/Replace, regex-опция), нумерация Forward/Reverse,
/// ширина номера (001).
/// </summary>
public sealed record MultiRenameOptions
{
    /// <summary>Начальный номер.</summary>
    public int StartNumber { get; init; } = 1;

    /// <summary>Ширина номера: 3 → «001». 0 или 1 — без выравнивания.</summary>
    public int NumberWidth { get; init; } = 0;

    /// <summary>Шаг нумерации: 1, 2, 3… или 1, 3, 5…</summary>
    public int NumberStep { get; init; } = 1;

    /// <summary>Режим счёта номера: Forward — 1, 2, 3…; Reverse — обратный отсчёт от начального (10, 9, 8…).</summary>
    public NumberingMode Numbering { get; init; } = NumberingMode.Forward;

    /// <summary>Правила поиска-и-замены в итоговом имени (применяются после подстановки токенов).</summary>
    public IReadOnlyList<SearchReplaceRule> SearchReplace { get; init; } = [];

    /// <summary>Валидация настроек: возвращает список проблем (пусто — всё в порядке).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (StartNumber < 0)
            errors.Add("Начальный номер должен быть ≥ 0");
        if (NumberWidth < 0)
            errors.Add("Ширина номера не может быть отрицательной");
        if (NumberStep == 0)
            errors.Add("Шаг нумерации не может быть нулевым");
        return errors;
    }
}

/// <summary>Результат построения плана массового переименования.</summary>
public sealed record MultiRenameResult(IReadOnlyList<RenamePlanItem> Plan, IReadOnlyList<string> Errors);

/// <summary>
/// Построение плана массового переименования по шаблону (стиль Total Commander, META-05).
/// Шаблон поддерживает токены:
/// <c>{n}</c> — номер (последовательность от начального, шаг и ширина настраиваются),
/// <c>{name}</c> — исходное имя без расширения,
/// <c>{ext}</c> — исходное расширение без точки,
/// <c>{y}</c>, <c>{m}</c>, <c>{d}</c>, <c>{y4}</c> — дата изменения файла (год/месяц/день),
/// <c>{ext2}</c> — расширение без ведущей точки (как {ext}).
/// Прочий текст шаблона копируется дословно; неизвестные токены остаются как есть.
/// После подстановки применяются правила поиска-и-замены из <see cref="MultiRenameOptions"/>.
/// </summary>
public static partial class MultiRenamePlanner
{
    /// <summary>Строит план переименования; ошибки — пустые/дубликаты имён, недопустимые символы.</summary>
    public static MultiRenameResult Build(
        IReadOnlyList<FileEntry> files, string template, int startNumber = 1)
        => Build(files, template, new MultiRenameOptions { StartNumber = startNumber });

    /// <summary>Строит план с расширенными настройками (META-05).</summary>
    public static MultiRenameResult Build(
        IReadOnlyList<FileEntry> files, string template, MultiRenameOptions options)
    {
        var plan = new List<RenamePlanItem>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        errors.AddRange(options.Validate());
        if (errors.Count > 0)
            return new MultiRenameResult([], errors);

        var inv = CultureInfo.InvariantCulture;
        // Reverse — обратный отсчёт от начального номера: 10, 9, 8…
        var direction = options.Numbering == NumberingMode.Reverse ? -1 : 1;

        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var number = options.StartNumber + i * options.NumberStep * direction;

            var newName = TokenRegex().Replace(template, m => m.Groups[1].Value.ToLowerInvariant() switch
            {
                "n" => FormatNumber(number, options.NumberWidth, inv),
                "name" => Path.GetFileNameWithoutExtension(file.Name),
                "ext" => Path.GetExtension(file.Name).TrimStart('.'),
                "ext2" => Path.GetExtension(file.Name).TrimStart('.'),
                "y" => file.Modified.ToString("yy", inv),
                "y4" => file.Modified.ToString("yyyy", inv),
                "m" => file.Modified.ToString("MM", inv),
                "d" => file.Modified.ToString("dd", inv),
                _ => m.Value, // неизвестный токен оставляем как есть
            });

            // Правила поиска-и-замены (META-05)
            foreach (var rule in options.SearchReplace)
                newName = rule.Apply(newName);

            // Проверки: пустое имя, недопустимые символы, дубликаты в рамках плана
            if (string.IsNullOrWhiteSpace(newName))
            {
                errors.Add($"{file.Name}: пустое новое имя — пропущено");
                continue;
            }
            if (newName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                errors.Add($"{file.Name}: недопустимые символы в имени \"{newName}\" — пропущено");
                continue;
            }
            if (!seen.Add(newName))
            {
                errors.Add($"{file.Name}: дубликат имени \"{newName}\" — пропущено");
                continue;
            }
            plan.Add(new RenamePlanItem(file.FullPath, file.Name, newName));
        }

        return new MultiRenameResult(plan, errors);
    }

    /// <summary>Форматирует номер с выравниванием по ширине (3 → «001» для 7).</summary>
    private static string FormatNumber(int number, int width, CultureInfo inv)
        => width > 1 ? number.ToString(inv).PadLeft(width, '0') : number.ToString(inv);

    /// <summary>Применяет план через <see cref="FileOperations"/>; собирает ошибки переименования.</summary>
    public static OperationResult Apply(FileOperations ops, IReadOnlyList<RenamePlanItem> plan)
    {
        var errors = new List<string>();
        var done = 0;
        foreach (var item in plan)
        {
            var result = ops.Rename(item.OldPath, item.NewName);
            if (result.Succeeded) done++; else errors.AddRange(result.Errors);
        }
        return new OperationResult(errors.Count == 0, done, errors);
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex TokenRegex();
}
