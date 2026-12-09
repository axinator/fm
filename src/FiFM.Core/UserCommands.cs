using System.Text;

namespace FiFM.Core;

/// <summary>
/// Пользовательская команда (CMD-03): имя для палитры и шаблон команды
/// с плейсхолдерами (см. <see cref="CommandPlaceholders"/>).
/// Хранится в конфигурации (config.json → UserCommands).
/// </summary>
public sealed class UserCommandEntry
{
    /// <summary>Имя команды в палитре.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Шаблон команды с плейсхолдерами (%p, %f, %n, %e).</summary>
    public string Template { get; set; } = string.Empty;
}

/// <summary>
/// Плейсхолдеры параметров команд (CMD-06):
/// <c>%p</c> — текущий каталог панели; <c>%f</c> — полный путь выбранного
/// файла; <c>%n</c> — имя выбранного файла без расширения; <c>%e</c> —
/// расширение без точки; <c>%%</c> — символ процента.
/// Неизвестные плейсхолдеры (<c>%x</c>) остаются без изменений.
/// Если файл не выбран, %f/%n/%e заменяются на пустую строку.
/// </summary>
public static class CommandPlaceholders
{
    /// <summary>Раскрывает плейсхолдеры шаблона в команду.</summary>
    public static string Expand(string template, string directory, string? selectedFile)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(directory);

        var name = selectedFile is null
            ? string.Empty
            : System.IO.Path.GetFileNameWithoutExtension(selectedFile);
        var ext = selectedFile is null
            ? string.Empty
            : System.IO.Path.GetExtension(selectedFile).TrimStart('.');

        var result = new StringBuilder(template.Length);
        for (var i = 0; i < template.Length; i++)
        {
            if (template[i] == '%' && i + 1 < template.Length)
            {
                string? replacement = template[i + 1] switch
                {
                    'p' => directory,
                    'f' => selectedFile ?? string.Empty,
                    'n' => name,
                    'e' => ext,
                    '%' => "%",
                    _ => null,
                };
                if (replacement is not null)
                {
                    result.Append(replacement);
                    i++; // пропустить символ плейсхолдера
                    continue;
                }
            }
            result.Append(template[i]);
        }
        return result.ToString();
    }
}