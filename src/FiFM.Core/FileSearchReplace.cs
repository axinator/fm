using System.IO.Enumeration;
using System.Text;
using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>
/// SRCH-05: параметры поиска и замены в содержимом файлов.
/// Работает по образцу TC «Search/Replace» (Ctrl+Shift+F): regex-паттерн,
/// подстановка с группами $1/${name}, учёт регистра, обход подкаталогов.
/// </summary>
public sealed class FileSearchReplaceOptions
{
    /// <summary>Паттерн поиска (текст или regex в зависимости от UseRegex).</summary>
    public required string Pattern { get; init; }

    /// <summary>Строка замены (пустая — удаление совпадений).</summary>
    public string Replacement { get; init; } = string.Empty;

    /// <summary>Использовать регулярное выражение (RegexOptions ECMAScript).</summary>
    public bool UseRegex { get; init; }

    /// <summary>Учитывать регистр при поиске.</summary>
    public bool CaseSensitive { get; init; }

    /// <summary>Заменять во всех файлах; false — только выделенные.</summary>
    public bool AllFiles { get; init; } = true;

    /// <summary>Обходить подкаталоги.</summary>
    public bool Subdirectories { get; init; } = true;

    /// <summary>Включать скрытые файлы.</summary>
    public bool ShowHidden { get; init; }

    /// <summary>Маска имён файлов (например, *.txt).</summary>
    public string FileMask { get; init; } = "*";

    /// <summary>Кодировка текста; null — автоопределение (UTF-8 → ANSI).</summary>
    public Encoding? Encoding { get; init; }
}

/// <summary>Одно найденное совпадение паттерна в файле.</summary>
/// <param name="Path">Полный путь файла.</param>
/// <param name="LineNumber">Номер строки (1-based).</param>
/// <param name="Line">Текст строки с совпадением.</param>
/// <param name="Column">Позиция совпадения в строке (0-based).</param>
/// <param name="Match">Сам текст совпадения.</param>
public sealed record ReplaceMatch(string Path, int LineNumber, string Line, int Column, string Match);

/// <summary>Результат поиска совпадений: список совпадений и ошибки файлов.</summary>
public sealed record SearchMatchesResult(
    IReadOnlyList<ReplaceMatch> Matches,
    IReadOnlyList<string> Errors)
{
    /// <summary>Число найденных совпадений.</summary>
    public int Count => Matches.Count;
}

/// <summary>Результат замены: сколько файлов изменено, сколько совпадений заменено, ошибки.</summary>
/// <param name="FilesChanged">Число изменённых файлов.</param>
/// <param name="Replacements">Число выполненных замен.</param>
/// <param name="Errors">Описания ошибок по файлам.</param>
public sealed record ReplaceResult(
    int FilesChanged,
    int Replacements,
    IReadOnlyList<string> Errors)
{
    /// <summary>Операция завершилась без критических ошибок.</summary>
    public bool Succeeded => Errors.Count == 0;
}

/// <summary>
/// SRCH-05: сервис поиска и замены в содержимом файлов.
/// Использует <see cref="IFileSystem"/> — работает на локальных,
/// удалённых (FTP/SFTP) панелях. Чтение/запись идут через OpenRead/OpenWrite
/// и декодированием с автоопределением кодировки (строго UTF-8, иначе ANSI),
/// как в <see cref="AdvancedSearchService"/>.
/// </summary>
public sealed class FileSearchReplaceService
{
    private readonly IFileSystem _fs;

    public FileSearchReplaceService(IFileSystem fs)
    {
        _fs = fs;
    }

    /// <summary>
    /// Ищет совпадения паттерна в файлах каталога. Возвращает список
    /// совпадений с номерами строк и ошибки чтения файлов. Некорректный
    /// паттерн возвращает результат с ошибкой вместо исключения.
    /// </summary>
    public SearchMatchesResult Search(FileSearchReplaceOptions options, string rootDir)
    {
        Regex matcher;
        try
        {
            matcher = BuildMatcher(options);
        }
        catch (ArgumentException ex)
        {
            return new SearchMatchesResult([], [$"Некорректный паттерн: {ex.Message}"]);
        }

        var matches = new List<ReplaceMatch>();
        var errors = new List<string>();
        foreach (var file in EnumerateFiles(options, rootDir, errors))
        {
            try
            {
                var text = DecodeFile(file, options.Encoding);
                var lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    foreach (Match m in matcher.Matches(line))
                    {
                        matches.Add(new ReplaceMatch(file, i + 1, line, m.Index, m.Value));
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{file}: {ex.Message}");
            }
        }
        return new SearchMatchesResult(matches, errors);
    }

    /// <summary>
    /// Выполняет замену в файлах каталога. Возвращает число изменённых файлов,
    /// число выполненных замен и ошибки. Если replacements == 0 — файлы
    /// не перезаписываются.
    /// </summary>
    public ReplaceResult Replace(FileSearchReplaceOptions options, string rootDir,
        Action<string>? progress = null)
    {
        Regex matcher;
        try
        {
            matcher = BuildMatcher(options);
        }
        catch (ArgumentException ex)
        {
            return new ReplaceResult(0, 0, [$"Некорректный паттерн: {ex.Message}"]);
        }
        int filesChanged = 0;
        int totalReplacements = 0;
        var errors = new List<string>();
        foreach (var file in EnumerateFiles(options, rootDir, errors))
        {
            try
            {
                var text = DecodeFile(file, options.Encoding);
                // Подсчёт и замена за один проход: считаем совпадения, затем заменяем
                var count = 0;
                var replaced = matcher.Replace(text, m =>
                {
                    count++;
                    return m.Result(options.Replacement);
                });
                if (count == 0) continue;

                // Запись результата поверх старого содержимого
                var bytes = options.Encoding?.GetBytes(replaced)
                    ?? new UTF8Encoding(false).GetBytes(replaced);
                using (var stream = _fs.OpenWrite(file))
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
                filesChanged++;
                totalReplacements += count;
                progress?.Invoke(file);
            }
            catch (Exception ex)
            {
                errors.Add($"{file}: {ex.Message}");
            }
        }
        return new ReplaceResult(filesChanged, totalReplacements, errors);
    }

    /// <summary>
    /// Строит регексподобный матчер: при UseRegex — скомпилированный
    /// <see cref="Regex"/> с флагом IgnoreCase, иначе — Regex с
    /// экранированным литеральным паттерном (замена подстрок).
    /// </summary>
    internal static Regex BuildMatcher(FileSearchReplaceOptions options)
    {
        var opts = RegexOptions.None;
        if (!options.CaseSensitive) opts |= RegexOptions.IgnoreCase;
        var pattern = options.UseRegex
            ? options.Pattern
            : Regex.Escape(options.Pattern);
        return new Regex(pattern, opts | RegexOptions.Compiled);
    }

    /// <summary>
    /// Перечисляет файлы для обработки: рекурсивно (или нет), по маске имён,
    /// с учётом скрытых файлов. Ошибки доступа к каталогам идут в errors.
    /// </summary>
    private IEnumerable<string> EnumerateFiles(FileSearchReplaceOptions options, string rootDir,
        List<string> errors)
    {
        var queue = new Stack<string>();
        queue.Push(rootDir);
        while (queue.Count > 0)
        {
            var dir = queue.Pop();
            IReadOnlyList<FileEntry> entries;
            try
            {
                entries = _fs.ListDirectory(dir, new DirectoryListOptions(
                    ShowHidden: options.ShowHidden));
            }
            catch (Exception ex)
            {
                errors.Add($"{dir}: {ex.Message}");
                continue;
            }
            foreach (var e in entries)
            {
                if (e.IsDirectory)
                {
                    if (options.Subdirectories)
                        queue.Push(e.FullPath);
                    continue;
                }
                if (!MatchMask(e.Name, options.FileMask))
                    continue;
                if (!options.ShowHidden && e.Name.StartsWith('.'))
                    continue;
                yield return e.FullPath;
            }
        }
    }

    /// <summary>Проверяет имя файла по маске (* и ? как в SimpleExpression).</summary>
    private static bool MatchMask(string name, string mask)
    {
        if (mask == "*" || string.IsNullOrEmpty(mask)) return true;
        return FileSystemName.MatchesSimpleExpression(mask, name, ignoreCase: true);
    }

    /// <summary>
    /// Декодирует файл: указанная кодировка либо автоопределение
    /// (строгий UTF-8, при ошибке — системная ANSI-кодировка Windows).
    /// </summary>
    private string DecodeFile(string path, Encoding? encoding)
    {
        var bytes = _fs.ReadAllBytes(path);
        if (encoding is not null) return encoding.GetString(bytes);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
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
}