using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>Режим поиска <see cref="AdvancedSearchService"/>.</summary>
public enum SearchMode
{
    /// <summary>По имени файла: простая маска или регулярное выражение.</summary>
    ByName,

    /// <summary>По содержимому: текст внутри файлов.</summary>
    ByContent,

    /// <summary>Поиск дубликатов: размер → частичный хеш → полное сравнение.</summary>
    Duplicates,
}

/// <summary>Параметры расширенного поиска (Поиск 2.0).</summary>
public sealed record AdvancedSearchOptions
{
    /// <summary>Режим поиска.</summary>
    public SearchMode Mode { get; init; } = SearchMode.ByName;

    /// <summary>Маска имени (или регулярное выражение при <see cref="UseRegex"/>).</summary>
    public string Mask { get; init; } = "*";

    /// <summary>Считать маску регулярным выражением (применяется к имени файла).</summary>
    public bool UseRegex { get; init; }

    /// <summary>Искать рекурсивно во всех подкаталогах.</summary>
    public bool Subdirectories { get; init; } = true;

    /// <summary>Включать скрытые файлы.</summary>
    public bool ShowHidden { get; init; }

    /// <summary>Минимальный размер файла в байтах; 0 — без ограничения.</summary>
    public long MinSize { get; init; }

    /// <summary>Текст для поиска по содержимому (режим <see cref="SearchMode.ByContent"/>).</summary>
    public string? ContentText { get; init; }

    /// <summary>Учитывать регистр (для regex-маски и поиска по содержимому).</summary>
    public bool CaseSensitive { get; init; }

    /// <summary>Кодировка для чтения файлов при поиске по содержимому; null — автоопределение.</summary>
    public Encoding? Encoding { get; init; }

    // ─── Фильтры по метаданным (SRCH-04) ─────────────────────────────

    /// <summary>Нижняя граница даты изменения (включительно); null — без ограничения.</summary>
    public DateTimeOffset? ModifiedAfter { get; init; }

    /// <summary>Верхняя граница даты изменения (включительно); null — без ограничения.</summary>
    public DateTimeOffset? ModifiedBefore { get; init; }

    /// <summary>Если задано — искать только элементы с этим атрибутом (например ReadOnly).</summary>
    public System.IO.FileAttributes? Attribute { get; init; }
}

/// <summary>Результат расширенного поиска с дополнительной информацией
/// (номер строки совпадения или номер группы дубликата).
/// GroupId (SRCH-06) — номер группы дубликата (null для обычных режимов поиска).</summary>
public sealed record AdvancedSearchHit(
    string FullPath, string Directory, FileEntry Entry, string? MatchInfo, int? GroupId = null);

/// <summary>Результат расширенного поиска: совпадения и ошибки доступа.</summary>
public sealed record AdvancedSearchResult(IReadOnlyList<AdvancedSearchHit> Hits, IReadOnlyList<string> Errors);

/// <summary>
/// SRCH-06 «Дубликаты 2.0»: группа файлов-дубликатов с размерами
/// и объёмом «съеденного» места (сумма размеров всех копий,
/// кроме первой — рекомендации оставить ORIGINAL — первый файл).
/// </summary>
public sealed record DuplicateGroup(
    int Number, long FileSize, IReadOnlyList<string> FilePaths)
{
    /// <summary>Объём места, занимаемого копиями (все файлы, кроме первого).</summary>
    public long WastedBytes => FileSize * (FilePaths.Count - 1);

    /// <summary>Человекочитаемое описание группы.</summary>
    public string Describe() =>
        $"Группа {Number}: {FilePaths.Count} файлов по {FileSize} байт, " +
        $"копии занимают {FileEntry.FormatSize(WastedBytes)}";
}

/// <summary>Результат поиска дубликатов с групповой сводкой (SRCH-06).</summary>
public sealed record DuplicateSearchResult(
    IReadOnlyList<AdvancedSearchHit> Hits,
    IReadOnlyList<string> Errors,
    IReadOnlyList<DuplicateGroup> Groups)
{
    /// <summary>Общий объём «съеденного» места всеми копиями (байты).</summary>
    public long TotalWastedBytes => Groups.Sum(g => g.WastedBytes);
}

/// <summary>
/// Расширенный поиск файлов (Поиск 2.0, аналог TC Search / MC Find File):
/// маски и регулярные выражения по имени, поиск по содержимому файлов
/// (текст, регистр, кодировки) и поиск дубликатов
/// (размер → частичный хеш первых 64 КБ → полное побайтовое сравнение).
/// </summary>
public sealed class AdvancedSearchService
{
    /// <summary>Размер префикса для частичного хеша при поиске дубликатов.</summary>
    private const int PrefixBytes = 64 * 1024;

    private readonly IFileSystem _fs;
    private readonly FiFM.Core.Archives.ArchiveService _archives;

    /// <summary>Регистрирует провайдер кодировок Windows (cp1251 и др.),
    /// чтобы поиск по содержимому мог читать legacy-файлы. Вызывается один раз.</summary>
    static AdvancedSearchService()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }
        catch (Exception)
        {
            // провайдер недоступен — будет использован UTF-8 сReplacement-символами
        }
    }

    public AdvancedSearchService(IFileSystem fs) : this(fs, null) { }

    /// <summary>Создаёт сервис поиска; <paramref name="archives"> — сервис архивов
    /// для поиска внутри архивов (SRCH-01); null — создаётся свой.</summary>
    public AdvancedSearchService(IFileSystem fs, FiFM.Core.Archives.ArchiveService? archives)
    {
        _fs = fs;
        _archives = archives ?? new FiFM.Core.Archives.ArchiveService();
    }

    /// <summary>Выполняет поиск в выбранном режиме.</summary>
    /// <exception cref="ArgumentException">Некорректное регулярное выражение маски.</exception>
    public AdvancedSearchResult Search(
        string root, AdvancedSearchOptions options,
        Action<string>? onProgress = null, CancellationToken cancellationToken = default)
        => options.Mode switch
        {
            SearchMode.ByContent => SearchByContent(root, options, onProgress, cancellationToken),
            SearchMode.Duplicates => FindDuplicates(root, options, onProgress, cancellationToken),
            _ => SearchByName(root, options, onProgress, cancellationToken),
        };

    // ─── Поиск по имени (маска или regex) ───────────────────────────────

    private AdvancedSearchResult SearchByName(
        string root, AdvancedSearchOptions options,
        Action<string>? onProgress, CancellationToken cancellationToken)
    {
        Regex? regex = null;
        if (options.UseRegex)
        {
            try
            {
                regex = new Regex(options.Mask,
                    options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException($"Некорректное регулярное выражение: {ex.Message}", ex);
            }
        }

        var hits = new List<AdvancedSearchHit>();
        var errors = new List<string>();
        foreach (var (entry, dir) in Enumerate(root, options, onProgress, cancellationToken, errors))
        {
            var matched = regex is not null
                ? regex.IsMatch(entry.Name)
                : FileSystemName.MatchesSimpleExpression(options.Mask, entry.Name, ignoreCase: true);
            if (matched)
                hits.Add(new AdvancedSearchHit(entry.FullPath, dir, entry, null));
        }
        return new AdvancedSearchResult(hits, errors);
    }

    // ─── Поиск по содержимому ───────────────────────────────────────────

    private AdvancedSearchResult SearchByContent(
        string root, AdvancedSearchOptions options,
        Action<string>? onProgress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(options.ContentText))
            throw new ArgumentException("Для поиска по содержимому укажите текст");

        var comparison = options.CaseSensitive
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        var matchesName = BuildNameMatcher(options);
        var hits = new List<AdvancedSearchHit>();
        var errors = new List<string>();
        foreach (var (entry, dir) in Enumerate(root, options, onProgress, cancellationToken, errors))
        {
            if (entry.IsDirectory) continue;
            if (!matchesName(entry.Name)) continue;

            try
            {
                var text = DecodeFile(entry.FullPath, options.Encoding);
                var index = text.IndexOf(options.ContentText, comparison);
                if (index >= 0)
                {
                    // Номер строки первого совпадения (1-based)
                    var line = text[..index].Count(c => c == '\n') + 1;
                    hits.Add(new AdvancedSearchHit(entry.FullPath, dir, entry, $"строка {line}"));
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{entry.FullPath}: {ex.Message}");
            }
        }
        return new AdvancedSearchResult(hits, errors);
    }

    /// <summary>
    /// SRCH-06 «Дубликаты 2.0»: поиск дубликатов с групповой сводкой —
    /// группы файлов, их размеры и объём «съеденного» места.
    /// Алгоритм трёхэтапный: размер → хеш первых 64 КБ → полное сравнение.
    /// </summary>
    public DuplicateSearchResult FindDuplicateGroups(
        string root, AdvancedSearchOptions options,
        Action<string>? onProgress = null, CancellationToken cancellationToken = default)
    {
        var result = FindDuplicates(root, options, onProgress, cancellationToken);

        var groups = new List<DuplicateGroup>();
        var byGroup = result.Hits
            .Where(h => h.GroupId is not null)
            .GroupBy(h => h.GroupId!.Value)
            .OrderBy(g => g.Key);
        foreach (var g in byGroup)
        {
            groups.Add(new DuplicateGroup(
                g.Key, g.First().Entry.Size, g.Select(h => h.FullPath).ToList()));
        }

        return new DuplicateSearchResult(result.Hits, result.Errors, groups);
    }

    // ─── Поиск дубликатов ───────────────────────────────────────────────

    private AdvancedSearchResult FindDuplicates(
        string root, AdvancedSearchOptions options,
        Action<string>? onProgress, CancellationToken cancellationToken)
    {
        var files = new List<(FileEntry Entry, string Dir)>();
        var errors = new List<string>();
        foreach (var item in Enumerate(root, options, onProgress, cancellationToken, errors))
            if (!item.Entry.IsDirectory)
                files.Add(item);

        var hits = new List<AdvancedSearchHit>();
        var groupNo = 0;

        // Этап 1: кандидаты — файлы одинакового размера
        foreach (var sizeGroup in files.GroupBy(f => f.Entry.Size).Where(g => g.Count() > 1))
        {
            // Этап 2: частичный хеш первых 64 КБ (дешёвая фильтрация)
            var byPrefix = new Dictionary<string, List<(FileEntry Entry, string Dir)>>();
            foreach (var item in sizeGroup)
            {
                var key = Convert.ToHexString(SHA256.HashData(ReadPrefix(item.Entry.FullPath)));
                if (!byPrefix.TryGetValue(key, out var list))
                    byPrefix[key] = list = [];
                list.Add(item);
            }

            // Этап 3: полное побайтовое сравнение внутри групп с равным префиксом
            foreach (var prefixGroup in byPrefix.Values.Where(g => g.Count > 1))
            {
                var exact = new List<List<(FileEntry Entry, string Dir)>>();
                foreach (var item in prefixGroup)
                {
                    var match = exact.FirstOrDefault(g => FilesEqual(g[0].Entry.FullPath, item.Entry.FullPath));
                    if (match is null) exact.Add([item]);
                    else match.Add(item);
                }

                foreach (var group in exact.Where(g => g.Count > 1))
                {
                    groupNo++;
                    foreach (var (entry, dir) in group)
                        hits.Add(new AdvancedSearchHit(entry.FullPath, dir, entry,
                            $"группа {groupNo} ({group.Count} файлов)", groupNo));
                }
            }
        }

        return new AdvancedSearchResult(hits, errors);
    }

    // ─── Вспомогательные методы ─────────────────────────────────────────

    /// <summary>Обход каталога: возвращает пары (элемент, каталог-родитель).
    /// Ошибки доступа к отдельным каталогам собираются в <paramref name="errors"/>,
    /// обход продолжается.</summary>
    private List<(FileEntry Entry, string Dir)> Enumerate(
        string root, AdvancedSearchOptions options,
        Action<string>? onProgress, CancellationToken cancellationToken, List<string> errors)
    {
        var result = new List<(FileEntry, string)>();
        var queue = new Stack<string>();
        queue.Push(root);

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = queue.Pop();
            onProgress?.Invoke(dir);

            try
            {
                // SRCH-01: архивные пути обходятся через ArchiveService, обычные — через ФС
                var items = FiFM.Core.Archives.ArchivePath.IsArchive(dir)
                    ? ListArchiveDirectory(dir, errors)
                    : _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true));

                foreach (var e in items)
                {
                    if (!options.ShowHidden && e.IsHidden) continue;
                    if (!e.IsDirectory && e.Size < options.MinSize) continue;

                    // SRCH-04: фильтры по метаданным (даты изменения, атрибут)
                    if (options.ModifiedAfter is { } after && e.Modified < after.LocalDateTime)
                        continue;
                    if (options.ModifiedBefore is { } before && e.Modified > before.LocalDateTime)
                        continue;
                    if (options.Attribute is { } attr && (e.Attributes & attr) == 0)
                        continue;

                    if (options.Subdirectories && e.IsDirectory)
                        queue.Push(e.FullPath);
                    result.Add((e, dir));
                }
            }
            catch (Exception ex)
            {
                // Недоступный каталог — пропускаем и продолжаем поиск
                errors.Add($"{dir}: {ex.Message}");
            }
        }
        return result;
    }

    /// <summary>
    /// SRCH-01: выписывает записи архива как элементы панели: вложенные пути
    /// сворачиваются в каталоги верхнего уровня (как <c>PanelModel.ListArchive</c>),
    /// рекурсия идёт по этим каталогам. Ошибки чтения архива попадают
    /// в <paramref name="errors"/>.
    /// </summary>
    private List<FileEntry> ListArchiveDirectory(string archiveDir, List<string> errors)
    {
        var result = new List<FileEntry>();
        FiFM.Core.Archives.ArchivePath.TrySplit(
            archiveDir, _archives.CanOpen, out var archiveFile, out var inner);
        try
        {
            foreach (var item in _archives.List(archiveFile))
            {
                // Нормализуем разделители и отсекаем внутренний каталог
                var name = item.Name.Replace('\\', '/').TrimStart('/');
                if (inner.Length > 0)
                {
                    if (!name.StartsWith(inner + "/", StringComparison.OrdinalIgnoreCase))
                        continue;
                    name = name[(inner.Length + 1)..];
                }
                if (name.Length == 0) continue; // сам каталог

                var slash = name.IndexOf('/');
                if (slash >= 0)
                {
                    // Вложенный путь — показываем каталог верхнего уровня
                    var topName = name[..(slash + 1)].TrimEnd('/');
                    if (!result.Any(e => e.IsDirectory && e.Name == topName))
                        result.Add(new FileEntry
                        {
                            FullPath = archiveDir + "/" + topName,
                            Name = topName,
                            IsDirectory = true,
                            Modified = item.Modified.LocalDateTime,
                        });
                    continue;
                }

                result.Add(new FileEntry
                {
                    FullPath = archiveDir + "/" + name,
                    Name = name,
                    IsDirectory = item.IsDirectory,
                    Size = item.Size,
                    Modified = item.Modified.LocalDateTime,
                });
            }
        }
        catch (Exception ex)
        {
            errors.Add($"{archiveDir}: {ex.Message}");
        }
        return result;
    }

    /// <summary>Создаёт матчер имён один раз (маска или скомпилированное regex).</summary>
    private static Func<string, bool> BuildNameMatcher(AdvancedSearchOptions options)
    {
        if (options.UseRegex)
        {
            var regex = new Regex(options.Mask,
                options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
            return regex.IsMatch;
        }
        return name => FileSystemName.MatchesSimpleExpression(options.Mask, name, ignoreCase: true);
    }

    /// <summary>Чтение файла: указанная кодировка либо автоопределение
    /// (строгий UTF-8, при ошибке — системная ANSI-кодировка Windows,
    /// при её недоступности — UTF-8 с replacement-символами).</summary>
    private string DecodeFile(string path, Encoding? encoding)
    {
        var bytes = ReadAllBytesAware(path);
        if (encoding is not null) return encoding.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // не UTF-8 — пробуем системную ANSI-кодировку (например, cp1251)
            try
            {
                return Encoding.GetEncoding(0).GetString(bytes);
            }
            catch (Exception)
            {
                return Encoding.Default.GetString(bytes);
            }
        }
    }

    /// <summary>Читает начало файла (до <see cref="PrefixBytes"/> включительно).</summary>
    private byte[] ReadPrefix(string path)
    {
        var bytes = ReadAllBytesAware(path);
        return bytes.Length <= PrefixBytes ? bytes : bytes.AsSpan(0, PrefixBytes).ToArray();
    }

    /// <summary>Полное побайтовое сравнение двух файлов.</summary>
    private bool FilesEqual(string a, string b)
    {
        try
        {
            return ReadAllBytesAware(a).AsSpan().SequenceEqual(ReadAllBytesAware(b));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// SRCH-01: читает файл с учётом архивных путей: «zip:C:\a.zip/inner.txt»
    /// — запись внутри архива, остальные пути — через файловую систему.
    /// </summary>
    private byte[] ReadAllBytesAware(string path)
    {
        if (FiFM.Core.Archives.ArchivePath.IsArchive(path))
        {
            FiFM.Core.Archives.ArchivePath.TrySplit(
                path, _archives.CanOpen, out var archiveFile, out var entryName);
            return _archives.ReadEntryBytes(archiveFile, entryName);
        }
        return _fs.ReadAllBytes(path);
    }
}