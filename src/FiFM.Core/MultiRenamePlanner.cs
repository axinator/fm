using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>Один пункт плана массового переименования (Ctrl+M).</summary>
public sealed record RenamePlanItem(string OldPath, string OldName, string NewName);

/// <summary>Результат построения плана массового переименования.</summary>
public sealed record MultiRenameResult(IReadOnlyList<RenamePlanItem> Plan, IReadOnlyList<string> Errors);

/// <summary>
/// Построение плана массового переименования по шаблону (стиль Total Commander).
/// Шаблон поддерживает токены:
/// {n} — номер (последовательность от начального),
/// {name} — исходное имя без расширения,
/// {ext} — исходное расширение без точки.
/// Прочий текст шаблона копируется дословно; неизвестные токены остаются как есть.
/// </summary>
public static partial class MultiRenamePlanner
{
    /// <summary>Строит план переименования; ошибки — пустые/дубликаты имён, недопустимые символы.</summary>
    public static MultiRenameResult Build(
        IReadOnlyList<FileEntry> files, string template, int startNumber = 1)
    {
        var plan = new List<RenamePlanItem>();
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            var newName = TokenRegex().Replace(template, m => m.Groups[1].Value.ToLowerInvariant() switch
            {
                "n" => (startNumber + i).ToString(System.Globalization.CultureInfo.InvariantCulture),
                "name" => Path.GetFileNameWithoutExtension(file.Name),
                "ext" => Path.GetExtension(file.Name).TrimStart('.'),
                _ => m.Value, // неизвестный токен оставляем как есть
            });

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
