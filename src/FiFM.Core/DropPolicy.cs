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
    /// <param name="targetDir">Целевой каталог.</param>
    /// <param name="sourcePaths">Пути источников переноса.</param>
    /// <param name="fs">Провайдер ФС цели (VFS-01: проверка каталога через IFileSystem);
    /// null — локальная ФС (обратная совместимость).</param>
    /// <returns>false, если цель пуста, совпадает с каталогом источника или является его подкаталогом.</returns>
    public static bool CanDrop(string targetDir, IEnumerable<string> sourcePaths, IFileSystem? fs = null)
    {
        if (string.IsNullOrWhiteSpace(targetDir)) return false;
        var target = Normalize(targetDir, fs?.SupportsPosixPaths ?? false);
        foreach (var source in sourcePaths)
        {
            if (string.IsNullOrWhiteSpace(source)) return false;
            // Источник — файл или каталог: сравниваем по их каталогу
            var src = DirectoryOf(source, fs);
            // Сброс в себя или в подкаталог источника запрещён
            if (string.Equals(src, target, StringComparison.Ordinal)) return false;
            if (target.StartsWith(src + '/', StringComparison.Ordinal)) return false;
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

    /// <summary>
    /// Нормализует путь для сравнения: разделители «/», без завершающего.
    /// </summary>
    /// <param name="path">Исходный путь.</param>
    /// <param name="posix">true — POSIX-путь удалённой ФС: GetFullPath неприменим
    /// (на Windows он превратил бы «/src» в «C:/src»); нормализация только разделителей.</param>
    private static string Normalize(string path, bool posix = false)
    {
        try
        {
            var full = posix
                ? path.Replace('\\', '/')
                : Path.GetFullPath(path).Replace(Path.DirectorySeparatorChar, '/');
            // Корень диска «C:/» и корень POSIX «/» не обрезаем
            if (full.Length != 3 && full != "/")
                full = full.TrimEnd('/');
            return full;
        }
        catch (Exception) { return path; }
    }

    /// <summary>Каталог, содержащий путь (для файла — его каталог, для каталога — он сам).</summary>
    private static string DirectoryOf(string path, IFileSystem? fs = null)
    {
        // POSIX-пути (удалённые панели) не прогоняем через GetFullPath
        var posix = fs?.SupportsPosixPaths ?? false;
        var full = Normalize(path, posix);
        // Путь без разделителя в конце может быть и файлом, и каталогом;
        // берём имя и проверяем существование как каталог
        try
        {
            // VFS-01: проверка через IFileSystem цели (работает и для удалённых панелей)
            if ((fs ?? new RealFileSystem()).IsDirectory(full)) return full;
        }
        catch (Exception) { /* недоступный путь */ }
        // ВАЖНО: Path.GetDirectoryName на пути с «/» возвращает путь с «\» —
        // нормализуем результат, иначе сравнение с target проваливается
        var dir = Path.GetDirectoryName(full);
        return dir is null ? full : Normalize(dir, posix);
    }
}