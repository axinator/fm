namespace FiFM.Core;

/// <summary>
/// Состояние сессии редактора (EDIT-02, этап 23): флаг «грязного» текста,
/// интервал автосохранения и обнаружение внешних изменений файла
/// (другая программа изменила его на диске). UI-таймер лишь опрашивает
/// сессию — вся логика покрыта модульными тестами.
/// </summary>
public sealed class EditorSession
{
    /// <summary>Путь редактируемого файла.</summary>
    public string Path { get; }

    /// <summary>Интервал автосохранения в мс; 0 — автосохранение отключено.</summary>
    public int AutoSaveIntervalMs { get; }

    /// <summary>Размер файла на диске на момент последнего снимка.</summary>
    public long DiskSize { get; private set; }

    /// <summary>Время изменения файла на диске на момент последнего снимка.</summary>
    public DateTime DiskModified { get; private set; }

    /// <summary>Есть несохранённые изменения текста.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Время последней правки текста (те же часы, что и вызовы UI).</summary>
    public DateTime LastEdit { get; private set; } = DateTime.MinValue;

    /// <summary>
    /// Создаёт сессию по снимку диска: размер и время изменения берутся из
    /// метаданных файла при открытии редактора.
    /// </summary>
    public EditorSession(string path, long diskSize, DateTime diskModified, int autoSaveIntervalMs = 2000)
    {
        Path = path;
        DiskSize = diskSize;
        DiskModified = diskModified;
        AutoSaveIntervalMs = autoSaveIntervalMs;
    }

    /// <summary>Помечает текст «грязным» (пользователь печатает).</summary>
    public void MarkDirty(DateTime now)
    {
        IsDirty = true;
        LastEdit = now;
    }

    /// <summary>Фиксирует успешное сохранение: чистит флаг и обновляет снимок диска.</summary>
    public void MarkSaved(long diskSize, DateTime diskModified, DateTime now)
    {
        IsDirty = false;
        DiskSize = diskSize;
        DiskModified = diskModified;
        LastEdit = now;
    }

    /// <summary>
    /// Нужно ли автосохранение: файл «грязный» и с последней правки прошло
    /// не меньше интервала.
    /// </summary>
    public bool ShouldAutoSave(DateTime now)
        => IsDirty && AutoSaveIntervalMs > 0
            && (now - LastEdit).TotalMilliseconds >= AutoSaveIntervalMs;

    /// <summary>
    /// Файл изменён извне: размер или время изменения на диске отличаются от
    /// снимка. Пока текст «грязный», внешние изменения не сообщаются —
    /// данные пользователя важнее.
    /// </summary>
    public bool IsExternallyModified(long diskSize, DateTime diskModified)
        => !IsDirty && (diskSize != DiskSize || diskModified != DiskModified);
}