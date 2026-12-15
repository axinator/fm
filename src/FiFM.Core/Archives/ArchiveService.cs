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

    /// <summary>Открывает поток чтения записи архива (ARC-06: потоковый
    /// тест целостности с проверкой CRC на лету).</summary>
    public Stream OpenEntry(string archiveFile, string entryName) =>
        Require(archiveFile).OpenEntry(archiveFile, entryName);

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

    /// <summary>
    /// VFS-06: максимальная глубина вложенности архивов (лимит).
    /// </summary>
    public const int MaxNestingDepth = NestedArchives.MaxDepth;

    /// <summary>
    /// VFS-06: проверяет, является ли запись архива вложенным архивом
    /// (определяется по сигнатуре содержимого, а не по расширению имени).
    /// </summary>
    /// <param name="archiveFile">Файл внешнего архива.</param>
    /// <param name="entryName">Имя записи внутри внешнего архива.</param>
    public bool IsNestedArchive(string archiveFile, string entryName)
    {
        // полная буферизация: поток провайдера может быть неseekable
        var bytes = ReadEntryBytes(archiveFile, entryName);
        using var stream = new MemoryStream(bytes, writable: false);
        return NestedArchives.IsArchiveStream(stream);
    }

    /// <summary>
    /// VFS-06: листинг вложенного архива — записи файла-архива внутри внешнего
    /// архива. Формат вложенности определяется по сигнатуре содержимого.
    /// </summary>
    /// <param name="archiveFile">Файл внешнего архива.</param>
    /// <param name="entryName">Имя записи-архива внутри внешнего архива.</param>
    /// <param name="depth">Текущая глубина (1 — первый уровень вложенности).</param>
    /// <exception cref="InvalidOperationException">Превышен лимит вложенности.</exception>
    public IReadOnlyList<ArchiveEntry> ListNested(string archiveFile, string entryName, int depth = 1)
    {
        if (depth > MaxNestingDepth)
            throw new InvalidOperationException($"Превышен лимит вложенности архивов ({MaxNestingDepth}).");

        var bytes = ReadEntryBytes(archiveFile, entryName);
        using var stream = new MemoryStream(bytes, writable: false);
        return NestedArchives.List(stream, System.IO.Path.GetFileName(entryName));
    }

    /// <summary>
    /// VFS-06: рекурсивно читает данные из вложенных архивов по пути
    /// вида «внутренний.zip/sub/file.txt». Каждый уровень определяется
    /// по сигнатуре; глубина ограничена <see cref="MaxNestingDepth"/>.
    /// </summary>
    /// <param name="archiveFile">Файл внешнего архива.</param>
    /// <param name="innerPath">Путь внутри архивов (сегменты через / или \).</param>
    /// <exception cref="FileNotFoundException">Сегмент пути не найден.</exception>
    /// <exception cref="InvalidOperationException">Превышен лимит вложенности.</exception>
    public byte[] ReadNestedEntry(string archiveFile, string innerPath)
    {
        var segments = innerPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            throw new ArgumentException("Пустой путь внутри архива.", nameof(innerPath));

        return ResolveOuter(archiveFile, segments, 0, "");
    }

    /// <summary>
    /// Обход сегментов на внешнем уровне с накопительным путём: записи архива
    /// имеют полные относительные имена, а каталоги могут быть неявными.
    /// </summary>
    private byte[] ResolveOuter(string archiveFile, string[] segments, int index, string accumulated)
    {
        var entries = List(archiveFile);
        var path = JoinPath(accumulated, segments[index]);
        var isLast = index == segments.Length - 1;

        var match = FindEntry(entries, path);
        if (match is not null && match.IsDirectory)
        {
            if (isLast) throw new InvalidOperationException($"«{path}» — каталог, а не файл.");
            return ResolveOuter(archiveFile, segments, index + 1, path);
        }

        if (match is not null)
        {
            // файл: последний сегмент — данные, иначе входим во вложенный архив
            // (вложенный архив — новый корень: накопленный путь не наследуется)
            if (isLast) return ReadEntryBytes(archiveFile, match.Name);
            var nestedBytes = ReadEntryBytes(archiveFile, match.Name);
            return ResolveNested(nestedBytes, match.Name, segments, index + 1, depth: 1, "");
        }

        // неявный каталог: записи с именем «path/...» считаются его содержимым
        if (HasChildren(entries, path))
        {
            if (isLast) throw new InvalidOperationException($"«{path}» — каталог, а не файл.");
            return ResolveOuter(archiveFile, segments, index + 1, path);
        }

        throw new FileNotFoundException($"Запись «{path}» не найдена в архиве «{archiveFile}».");
    }

    /// <summary>Рекурсивный обход сегментов внутри вложенных архивов (буферы в памяти).</summary>
    private static byte[] ResolveNested(
        byte[] archiveBytes,
        string displayName,
        string[] segments,
        int index,
        int depth,
        string accumulated)
    {
        if (depth > MaxNestingDepth)
            throw new InvalidOperationException($"Превышен лимит вложенности архивов ({MaxNestingDepth}).");

        using var probe = new MemoryStream(archiveBytes, writable: false);
        if (!NestedArchives.IsArchiveStream(probe))
            throw new InvalidDataException($"«{displayName}» не является поддерживаемым архивом.");

        var entries = NestedArchives.List(new MemoryStream(archiveBytes, writable: false), displayName);
        var path = JoinPath(accumulated, segments[index]);
        var isLast = index == segments.Length - 1;

        var match = FindEntry(entries, path);
        if (match is not null && match.IsDirectory)
        {
            if (isLast) throw new InvalidOperationException($"«{path}» — каталог, а не файл.");
            return ResolveNested(archiveBytes, displayName, segments, index + 1, depth, path);
        }

        if (match is not null)
        {
            var data = ReadAllBytes(NestedArchives.OpenEntry(new MemoryStream(archiveBytes, writable: false), match.Name));
            if (isLast) return data;
            return ResolveNested(data, match.Name, segments, index + 1, depth + 1, path);
        }

        // неявный каталог
        if (HasChildren(entries, path))
        {
            if (isLast) throw new InvalidOperationException($"«{path}» — каталог, а не файл.");
            return ResolveNested(archiveBytes, displayName, segments, index + 1, depth, path);
        }

        throw new FileNotFoundException($"Запись «{path}» не найдена в архиве «{displayName}».");
    }

    private static string JoinPath(string accumulated, string segment) =>
        accumulated.Length == 0 ? segment : accumulated + "/" + segment;

    private static byte[] ReadAllBytes(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    /// <summary>Поиск записи по имени сегмента: без учёта регистра, с учётом хвоста «/» у каталогов.</summary>
    private static ArchiveEntry? FindEntry(IReadOnlyList<ArchiveEntry> entries, string segment)
    {
        foreach (var entry in entries)
        {
            var name = entry.Name.TrimEnd('/');
            if (name.Equals(segment, StringComparison.OrdinalIgnoreCase)) return entry;
        }

        return null;
    }

    /// <summary>Есть ли в архиве записи внутри каталога с данным именем (неявные каталоги zip/tar).</summary>
    private static bool HasChildren(IReadOnlyList<ArchiveEntry> entries, string segment)
    {
        var prefix = segment + "/";
        foreach (var entry in entries)
        {
            if (entry.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    /// <summary>Находит поставщика для файла; null, если формат не поддерживается.</summary>
    private IArchiveProvider? Find(string archiveFile) =>
        _providers.FirstOrDefault(p => p.CanOpen(archiveFile));

    /// <summary>Возвращает поставщика или бросает понятную ошибку.</summary>
    private IArchiveProvider Require(string archiveFile) =>
        Find(archiveFile) ?? throw new NotSupportedException(
            $"Формат архива «{archiveFile}» не поддерживается.");
}