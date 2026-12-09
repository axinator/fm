namespace FiFM.Core;

/// <summary>
/// Ограничения записи (EDIT-03, этап 23): проверка права записи перед
/// сохранением/операциями. Возвращает понятную причину отказа либо null,
/// если запись разрешена. Используется редактором и операциями.
/// </summary>
public static class WriteGuard
{
    /// <summary>
    /// Проверяет, можно ли записать в файл по его сведениям с диска.
    /// <paramref name="info"/> — результат GetFileInfo (null, если файл не найден).
    /// </summary>
    public static string? CheckWritable(FileEntry? info)
    {
        if (info is null)
            return "Файл не найден на диске.";
        if (info.IsDirectory)
            return "Путь указывает на каталог — запись в каталог невозможна.";
        if (info.IsReadOnly)
            return "Файл помечен атрибутом «только чтение».";
        return null;
    }

    /// <summary>
    /// Бросает <see cref="InvalidDataException"/> с причиной <see cref="CheckWritable"/>,
    /// если запись запрещена; иначе ничего не делает.
    /// </summary>
    public static void EnsureWritable(FileEntry? info)
    {
        if (CheckWritable(info) is string reason)
            throw new InvalidDataException(reason);
    }
}