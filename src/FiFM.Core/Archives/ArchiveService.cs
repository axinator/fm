namespace FiFM.Core.Archives;

/// <summary>
/// Сервис архивов: маршрутизирует запросы между поставщиками форматов
/// (zip, gz, tar, zst, 7z, rar) и предоставляет единые операции для UI.
/// </summary>
public sealed class ArchiveService
{
    private readonly List<IArchiveProvider> _providers;

    /// <summary>Создаёт сервис с поставщиками по умолчанию (zip, gz, tar, zst, 7z, rar).</summary>
    public ArchiveService() : this(DefaultProviders())
    {
    }

    /// <summary>Создаёт сервис с указанными поставщиками (для тестов и расширений).</summary>
    public ArchiveService(IEnumerable<IArchiveProvider> providers)
    {
        _providers = providers.ToList();
    }

    /// <summary>Поставщики форматов по умолчанию (ARC-03: + zst, 7z, rar, bz2, xz).</summary>
    public static IReadOnlyList<IArchiveProvider> DefaultProviders() =>
        [
            new ZipArchiveProvider(),
            new GzipArchiveProvider(),
            new TarArchiveProvider(),
            new ZstandardArchiveProvider(),
            new SharpCompressArchiveProvider("7z", ".7z"),
            new SharpCompressArchiveProvider("rar", ".rar"),
            // Составные расширения — до однофайловых поставщиков (первое совпадение побеждает)
            new SharpCompressArchiveProvider("tar.bz2", ".tar.bz2"),
            new SharpCompressArchiveProvider("tar.xz", ".tar.xz"),
            new BZip2ArchiveProvider(),
            new XzArchiveProvider(),
        ];

    /// <summary>Проверяет, поддерживается ли архив (любым из поставщиков).</summary>
    public bool IsSupportedArchive(string archiveFile) =>
        _providers.Any(p => p.CanOpen(archiveFile));

    /// <summary>Формат архива ("zip", "gz", "tar") или null, если не поддерживается.</summary>
    public string? GetFormat(string archiveFile)
    {
        var provider = Find(archiveFile);
        return provider?.Format;
    }

    /// <summary>Списывает содержимое архива; бросает исключение при ошибке.</summary>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile) =>
        Require(archiveFile).List(archiveFile);

    /// <summary>Проверяет, может ли какой-либо провайдер открыть файл как архив
    /// (SRCH-01: разбор архивных путей при поиске).</summary>
    public bool CanOpen(string archiveFile) => Find(archiveFile) is not null;

    /// <summary>Читает файл из архива как текст (UTF-8).</summary>
    public string ReadEntryText(string archiveFile, string entryName)
    {
        using var stream = Require(archiveFile).OpenEntry(archiveFile, entryName);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>Читает файл из архива в байты.</summary>
    public byte[] ReadEntryBytes(string archiveFile, string entryName)
    {
        using var stream = Require(archiveFile).OpenEntry(archiveFile, entryName);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>
    /// Извлекает запись в целевой каталог.
    /// Возвращает количество извлечённых файлов.
    /// </summary>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite) =>
        Require(archiveFile).Extract(archiveFile, entryName, destinationDir, overwrite);

    /// <summary>Извлекает все записи архива в целевой каталог.</summary>
    public int ExtractAll(string archiveFile, string destinationDir, bool overwrite)
    {
        var total = 0;
        foreach (var entry in List(archiveFile))
            total += Extract(archiveFile, entry.Name, destinationDir, overwrite);
        return total;
    }

    /// <summary>Находит поставщика для файла; null, если формат не поддерживается.</summary>
    private IArchiveProvider? Find(string archiveFile) =>
        _providers.FirstOrDefault(p => p.CanOpen(archiveFile));

    /// <summary>Возвращает поставщика или бросает понятную ошибку.</summary>
    private IArchiveProvider Require(string archiveFile) =>
        Find(archiveFile) ?? throw new NotSupportedException(
            $"Формат архива «{archiveFile}» не поддерживается.");
}