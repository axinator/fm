namespace FiFM.Core;

/// <summary>
/// Анализатор дискового пространства (PNL-06): строит карту occupied-места
/// по-верхнему уровню — для каждого корневого каталога считаем размер
/// (переиспользуем <see cref="DirectorySizeService"/>) и топ-N самых
/// «тяжёлых» подкаталогов. Работает через <see cref="IFileSystem"/>,
/// поэтому применим и к сетевым провайдерам.
/// </summary>
public sealed class DiskUsageAnalyzer
{
    /// <summary>Узел карты дискового использования.</summary>
    /// <param name="Path">Абсолютный путь узла.</param>
    /// <param name="Name">Имя каталога.</param>
    /// <param name="Bytes">Рекурсивный размер в байтах.</param>
    /// <param name="Children">Дочерние узлы (топ подкаталоги).</param>
    public sealed record UsageNode(string Path, string Name, long Bytes, IReadOnlyList<UsageNode> Children)
    {
        /// <summary>Человекочитаемый размер.</summary>
        public string SizeText => FileEntry.FormatSize(Bytes);

        /// <summary>Доля от размера родителя (0..1); для корня — 1.</summary>
        public double ShareOf(IReadOnlyList<UsageNode> siblings)
        {
            var total = siblings.Sum(s => s.Bytes);
            return total <= 0 ? 0 : (double)Bytes / total;
        }
    }

    /// <summary>Сколько подкаталогов показывать у каждого корневого узла.</summary>
    public const int TopChildrenCount = 10;

    private readonly IFileSystem _fs;
    private readonly DirectorySizeService _sizes;

    public DiskUsageAnalyzer(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
        _sizes = new DirectorySizeService(fs);
    }

    /// <summary>
    /// Строит карту использования каталога <paramref name="path"/>:
    /// сам каталог + его подкаталоги первого уровня (отсортированы по убыванию размера),
    /// у каждого — топ-<see cref="TopChildrenCount"/> подкаталогов.
    /// </summary>
    public UsageNode Analyze(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Путь не задан.", nameof(path));

        var children = ListSubdirectories(path);
        var nodes = children
            .Select(dir => BuildNode(dir, depth: 1))
            .OrderByDescending(n => n.Bytes)
            .ToList();

        var root = _sizes.Measure(path);
        return new UsageNode(path, System.IO.Path.GetFileName(path.TrimEnd('/', '\\')), root.TotalBytes, nodes);
    }

    private UsageNode BuildNode(string dir, int depth)
    {
        var r = _sizes.Measure(dir);
        var children = depth < 2
            ? ListSubdirectories(dir)
                .Select(child => BuildNode(child, depth + 1))
                .OrderByDescending(n => n.Bytes)
                .Take(TopChildrenCount)
                .ToList()
            : [];
        return new UsageNode(dir, System.IO.Path.GetFileName(dir.TrimEnd('/', '\\')), r.TotalBytes, children);
    }

    private List<string> ListSubdirectories(string dir)
    {
        try
        {
            return _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: true))
                .Where(e => e.IsDirectory && !e.IsParent)
                .Select(e => e.FullPath)
                .ToList();
        }
        catch
        {
            return [];
        }
    }
}