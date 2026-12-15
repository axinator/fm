namespace FiFM.Core.Archives;

/// <summary>
/// Тест целостности архива (ARC-06): полное чтение каждой записи архива
/// с подсчётом фактического объёма и сверкой с объявленным размером.
/// Чтение через <see cref="IArchiveProvider"/> даёт бесплатную проверку
/// контрольных сумм форматов, где они есть (CRC-32 в ZIP, CRC-64 в 7z и т.д.) —
/// повреждённые данные проявляются исключением при чтении.
/// </summary>
public sealed class ArchiveIntegrityService
{
    private readonly ArchiveService _archiveService;

    /// <summary>Размер буфера потокового чтения.</summary>
    public const int BufferSize = 1024 * 1024;

    /// <summary>Создать сервис над стандартным набором провайдеров.</summary>
    public ArchiveIntegrityService() : this(new ArchiveService()) { }

    /// <summary>Создать сервис над указанным сервисом архивов.</summary>
    public ArchiveIntegrityService(ArchiveService archiveService)
        => _archiveService = archiveService ?? throw new ArgumentNullException(nameof(archiveService));

    /// <summary>Проверить целостность архива.</summary>
    /// <param name="archiveFile">Путь к архиву.</param>
    /// <param name="progress">Прогресс (проверено записей, всего записей, имя текущей).</param>
    public IntegrityResult Test(string archiveFile, IProgress<TransferProgress>? progress = null)
    {
        var errors = new List<string>();

        IReadOnlyList<ArchiveEntry> entries;
        try
        {
            entries = _archiveService.List(archiveFile);
        }
        catch (Exception ex)
        {
            return new IntegrityResult(false, 0, 0, errors.Append($"Не удалось открыть архив: {ex.Message}").ToList(), null);
        }

        long bytesChecked = 0;
        int index = 0;
        foreach (var entry in entries)
        {
            if (entry.IsDirectory) continue;
            index++;
            try
            {
                // Полное потоковое чтение: CRC форматов проверяется на лету
                using var stream = _archiveService.OpenEntry(archiveFile, entry.Name);
                var buffer = new byte[BufferSize];
                long read;
                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    bytesChecked += read;

                if (entry.Size > 0 && bytesChecked - entry.Size < 0)
                    errors.Add($"Запись «{entry.Name}»: прочитано меньше байт, чем объявлено");
            }
            catch (Exception ex)
            {
                errors.Add($"Запись «{entry.Name}» повреждена: {ex.Message}");
            }
            progress?.Report(new TransferProgress(index, entries.Count(e => !e.IsDirectory), entry.Name));
        }

        return new IntegrityResult(errors.Count == 0, index, bytesChecked, errors, archiveFile);
    }

    /// <summary>
    /// Быстрая проверка: достаточно ли открытых заголовков (без полного чтения).
    /// Ловит обрывы файла и повреждение таблицы записей.
    /// </summary>
    public bool QuickTest(string archiveFile)
    {
        try
        {
            _ = _archiveService.List(archiveFile);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Результат теста целостности архива.</summary>
/// <param name="IsIntact">Архив цел.</param>
/// <param name="EntriesChecked">Число проверенных записей.</param>
/// <param name="BytesChecked">Всего прочитано байт.</param>
/// <param name="Errors">Описания проблем.</param>
/// <param name="ArchiveFile">Проверенный архив.</param>
public sealed record IntegrityResult(
    bool IsIntact,
    int EntriesChecked,
    long BytesChecked,
    IReadOnlyList<string> Errors,
    string? ArchiveFile);