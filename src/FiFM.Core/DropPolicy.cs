namespace FiFM.Core;

/// <summary>Действие при сбросе (drop) элементов в панель — стиль TC/MC drag&drop.</summary>
public enum DropAction
{
    /// <summary>Копировать элементы.</summary>
    Copy,

    /// <summary>Переместить элементы.</summary>
    Move,

    /// <summary>Отменить сброс (выбор не сделан).</summary>
    Cancel,
}

/// <summary>Политика drag&drop: проверка допустимости и выбор действия по модификаторам.</summary>
public static class DropPolicy
{
    /// <summary>Проверяет, разрешён ли сброс в целевой каталог.</summary>
    /// <returns>false, если цель пуста, совпадает с каталогом источника или является его подкаталогом.</returns>
    public static bool CanDrop(string targetDir, IEnumerable<string> sourcePaths)
    {
        if (string.IsNullOrWhiteSpace(targetDir)) return false;
        var target = Normalize(targetDir);
        foreach (var source in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(source)) return false;
            // Источник — файл или каталог: сравниваем по их каталогу
            var src = DirectoryOf(source);
            // Сброс в себя или в подкаталог источника запрещён
            if (string.Equals(src, target, StringComparison.Ordinal)) return false;
            if (target.StartsWith(src + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
        }
        return true;
    }

    /// <summary>
    /// Определяет действие по модификаторам клавиш при сбросе:
    /// Ctrl — копирование, Shift — перемещение, без модификаторов — запрос выбора.
    /// </summary>
    public static DropAction ActionFromModifiers(bool ctrlPressed, bool shiftPressed)
    {
        if (ctrlPressed && shiftPressed) return DropAction.Cancel; // конфликт — отмена
        if (ctrlPressed) return DropAction.Copy;
        if (shiftPressed) return DropAction.Move;
        return DropAction.Cancel; // UI запрашивает у пользователя «Копировать/Переместить»
    }

    /// <summary>Нормализует путь (полный путь без завершающего разделителя).</summary>
    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar); }
        catch (Exception) { return path; }
    }

    /// <summary>Каталог, содержащий путь (для файла — его каталог, для каталога — он сам).</summary>
    private static string DirectoryOf(string path)
    {
        var full = Normalize(path);
        // Путь без разделителя в конце может быть и файлом, и каталогом;
        // берём имя и проверяем существование как каталог
        try
        {
            if (Directory.Exists(full)) return full;
        }
        catch (Exception) { /* недоступный путь */ }
        return Path.GetDirectoryName(full) ?? full;
    }
}