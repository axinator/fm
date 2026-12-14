namespace FiFM.Core;

/// <summary>
/// Сервис изменения дат/времени элементов (META-01, этап 25).
/// Работает только через <see cref="IFileSystem"/> и объявленные
/// возможности (флаг <see cref="FsCapabilityKind.FileTimes"/>);
/// для неподдерживающих ФС метод бросает <see cref="NotSupportedException"/>,
/// а UI деградирует по флагам capabilities.
/// </summary>
public sealed class FileTimesService
{
    /// <summary>Проверяет, поддерживает ли ФС чтение/запись дат.</summary>
    public static bool Supports(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        return fs.Capabilities.SupportsFileTimes;
    }

    /// <summary>
    /// Читает даты/время элемента.
    /// </summary>
    /// <exception cref="NotSupportedException">ФС не поддерживает даты.</exception>
    /// <exception cref="FileNotFoundException">Путь не существует.</exception>
    public FileTimes Get(IFileSystem fs, string path)
    {
        ArgumentNullException.ThrowIfNull(fs);
        if (!Supports(fs))
            throw new NotSupportedException("ФС не поддерживает даты и время");
        return fs.GetFileTimes(path);
    }

    /// <summary>
    /// Устанавливает даты элемента. Параметры null — «оставить без изменения».
    /// </summary>
    /// <exception cref="NotSupportedException">ФС не поддерживает даты.</exception>
    /// <exception cref="ArgumentException">Не задана ни одна дата или год вне диапазона.</exception>
    /// <exception cref="FileNotFoundException">Путь не существует.</exception>
    public void Set(IFileSystem fs, string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        ArgumentNullException.ThrowIfNull(fs);
        if (!Supports(fs))
            throw new NotSupportedException("ФС не поддерживает даты и время");

        // Валидация: хотя бы одна дата должна быть задана
        if (created is null && lastAccess is null && lastWrite is null)
            throw new ArgumentException("Не задана ни одна дата", nameof(path));

        Validate("создания", created);
        Validate("доступа", lastAccess);
        Validate("записи", lastWrite);

        if (!fs.Exists(path))
            throw new FileNotFoundException($"Элемент не найден: {path}", path);

        fs.SetFileTimes(path, created, lastAccess, lastWrite);
    }

    /// <summary>
    /// Применяет даты к списку путей (пакетный режим): ошибки одного
    /// элемента не прерывают обработку остальных.
    /// </summary>
    public FileTimesBatchResult ApplyBatch(
        IFileSystem fs, IEnumerable<string> paths,
        DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(paths);
        if (!Supports(fs))
            throw new NotSupportedException("ФС не поддерживает даты и время");
        if (created is null && lastAccess is null && lastWrite is null)
            throw new ArgumentException("Не задана ни одна дата", nameof(paths));

        var errors = new List<string>();
        var succeeded = 0;
        foreach (var path in paths)
        {
            try
            {
                Set(fs, path, created, lastAccess, lastWrite);
                succeeded++;
            }
            catch (Exception ex)
            {
                errors.Add($"{path}: {ex.Message}");
            }
        }
        return new FileTimesBatchResult(succeeded, errors.Count, errors);
    }

    /// <summary>Проверяет допустимость одной даты (год в диапазоне 1601..9999).</summary>
    private static void Validate(string kind, DateTime? value)
    {
        if (value is { } v && !FileTimes.IsValidYear(v))
            throw new ArgumentException(
                $"Недопустимый год даты {kind}: {v.Year} (ожидается {FileTimes.MinYear}..{FileTimes.MaxYear})");
    }
}
