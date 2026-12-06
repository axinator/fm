using System.IO.Enumeration;

namespace FiFM.Core;

/// <summary>Параметры поиска файлов (диалог Alt+F7).</summary>
public sealed record SearchOptions
{
    /// <summary>Маска имени, например *.txt. По умолчанию — все файлы.</summary>
    public string Mask { get; init; } = "*";

    /// <summary>Искать рекурсивно во всех подкаталогах.</summary>
    public bool Subdirectories { get; init; } = true;

    /// <summary>Включать скрытые файлы.</summary>
    public bool ShowHidden { get; init; }

    /// <summary>Минимальный размер файла в байтах; 0 — без ограничения.</summary>
    public long MinSize { get; init; }
}

/// <summary>Результат одного совпадения поиска.</summary>
public sealed record SearchHit(string FullPath, string Directory, FileEntry Entry);

/// <summary>Результат поиска: совпадения и ошибки доступа.</summary>
public sealed record SearchResult(IReadOnlyList<SearchHit> Hits, IReadOnlyList<string> Errors);

/// <summary>
/// Поиск файлов по маске в каталоге и подкаталогах.
/// Ошибки доступа к отдельным каталогам собираются в список ошибок,
/// поиск продолжается; поддерживается отмена через <see cref="CancellationToken"/>.
/// </summary>
public sealed class SearchService
{
    private readonly IFileSystem _fs;

    public SearchService(IFileSystem fs) => _fs = fs;

    /// <summary>
    /// Выполняет поиск. Возвращает совпадения и ошибки доступа
    /// (недоступные каталоги пропускаются, поиск не прерывается).
    /// </summary>
    /// <param name="root">Каталог начала поиска.</param>
    /// <param name="options">Параметры поиска.</param>
    /// <param name="onProgress">Вызывается для каждого посещённого каталога.</param>
    /// <param name="cancellationToken">Отмена поиска.</param>
    public SearchResult Search(
        string root, SearchOptions options,
        Action<string>? onProgress = null, CancellationToken cancellationToken = default)
    {
        var hits = new List<SearchHit>();
        var errors = new List<string>();
        var queue = new Stack<string>();
        queue.Push(root);

        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = queue.Pop();
            onProgress?.Invoke(dir);

            try
            {
                // Читаем каталог целиком (скрытые фильтруем сами)
                foreach (var e in _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true)))
                {
                    if (!options.ShowHidden && e.IsHidden) continue;
                    if (!e.IsDirectory && e.Size < options.MinSize) continue;
                    if (FileSystemName.MatchesSimpleExpression(options.Mask, e.Name, ignoreCase: true))
                        hits.Add(new SearchHit(e.FullPath, dir, e));
                    if (options.Subdirectories && e.IsDirectory)
                        queue.Push(e.FullPath);
                }
            }
            catch (Exception ex)
            {
                // Недоступный каталог — пропускаем и продолжаем поиск
                errors.Add($"{dir}: {ex.Message}");
            }
        }

        return new SearchResult(hits, errors);
    }
}
