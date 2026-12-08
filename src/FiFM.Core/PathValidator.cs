namespace FiFM.Core;

/// <summary>Результат валидации: успех или описание ошибки (SEC-04).</summary>
/// <param name="IsValid">true — путь/имя допустимы.</param>
/// <param name="Error">Текст ошибки для пользователя (null при успехе).</param>
public readonly record struct ValidationResult(bool IsValid, string? Error)
{
    /// <summary>Успешная валидация.</summary>
    public static ValidationResult Ok() => new(true, null);

    /// <summary>Ошибка валидации с текстом для пользователя.</summary>
    public static ValidationResult Fail(string error) => new(false, error);
}

/// <summary>
/// Валидация имён и путей (SEC-04): защита от недопустимых символов,
/// зарезервированных имён Windows, переходов «..» и служебных имён.
/// Используется перед созданием файлов/каталогов и переименованием.
/// </summary>
public static class PathValidator
{
    /// <summary>Зарезервированные имена Windows (без расширений).</summary>
    private static readonly HashSet<string> WindowsReserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Проверяет допустимость имени файла/каталога.</summary>
    /// <param name="name">Имя (без пути).</param>
    /// <param name="posix">true — POSIX-имя (FTP/SFTP/in-memory), false — имя ОС (Windows-правила).</param>
    public static ValidationResult ValidateName(string? name, bool posix = false)
    {
        if (string.IsNullOrWhiteSpace(name))
            return ValidationResult.Fail("Имя не может быть пустым");
        if (name is "." or "..")
            return ValidationResult.Fail("Имя не может быть «.» или «..»");

        if (posix)
        {
            // POSIX: запрет только «/» (и NUL по смыслу)
            if (name.Contains('/', StringComparison.Ordinal))
                return ValidationResult.Fail("Имя не может содержать «/»");
            return ValidationResult.Ok();
        }

        // Windows-правила
        foreach (var c in name)
        {
            if (c < ' ' || "<>:\"/\\|?*".Contains(c))
                return ValidationResult.Fail($"Недопустимый символ «{c}» в имени");
        }
        if (name.EndsWith(' ') || name.EndsWith('.'))
            return ValidationResult.Fail("Имя не может заканчиваться пробелом или точкой");
        var stem = name.Split('.')[0];
        if (WindowsReserved.Contains(stem))
            return ValidationResult.Fail($"Имя «{stem}» зарезервировано в Windows");
        return ValidationResult.Ok();
    }

    /// <summary>
    /// Проверяет допустимость пути: без «..»-переходов (защита от zip-slip/
    /// случайного выхода из рабочего каталога) и без недопустимых символов.
    /// </summary>
    /// <param name="path">Путь (абсолютный или относительный).</param>
    /// <param name="posix">true — POSIX-путь, false — путь Windows.</param>
    public static ValidationResult ValidatePath(string? path, bool posix = false)
    {
        if (string.IsNullOrWhiteSpace(path))
            return ValidationResult.Fail("Путь не может быть пустым");

        // Нормализуем разделители для анализа
        var normalized = path.Replace('\\', '/');

        foreach (var segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
                return ValidationResult.Fail("Путь не может содержать «..»");
            if (segment == ".")
                continue; // «.» допустим, схлопывается
            // Сегмент диска Windows («C:") — исключение из проверки имени
            if (!posix && segment.Length == 2 && segment[1] == ':' && char.IsLetter(segment[0]))
                continue;
            var nameResult = ValidateName(segment, posix);
            if (!nameResult.IsValid)
                return ValidationResult.Fail($"Сегмент пути: {nameResult.Error}");
        }

        if (!posix)
        {
            // Недопустимые символы Windows в корне/диске проверяются ValidateName по сегментам;
            // дополнительно отклоняем пути с управляющими символами
            foreach (var c in path)
                if (c < ' ')
                    return ValidationResult.Fail("Путь содержит управляющие символы");
        }
        return ValidationResult.Ok();
    }
}