namespace FiFM.Core;

/// <summary>
/// Узел дерева каталогов (стиль MC Directory Tree / TC tree view).
/// Дочерние узлы загружаются лениво при раскрытии.
/// </summary>
public sealed class DirectoryTreeNode
{
    /// <summary>Создаёт корневой узел каталога.</summary>
    public DirectoryTreeNode(string path, bool isRoot = false)
    {
        Path = path;
        Name = isRoot ? path : System.IO.Path.GetFileName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar));
        if (string.IsNullOrEmpty(Name)) Name = path;
    }

    /// <summary>Полный путь каталога.</summary>
    public string Path { get; }

    /// <summary>Отображаемое имя (имя каталога; для корня — путь).</summary>
    public string Name { get; }

    /// <summary>Есть ли у каталога подкаталоги (ленивая проверка).</summary>
    public bool HasChildren { get; private set; }

    /// <summary>Дочерние каталоги (заполняются при раскрытии).</summary>
    public IReadOnlyList<DirectoryTreeNode> Children { get; private set; } = [];

    /// <summary>Раскрыт ли узел в UI.</summary>
    public bool IsExpanded { get; set; }

    /// <summary>Загружает дочерние каталоги (лениво, один раз).</summary>
    public void LoadChildren(IFileSystem fs)
    {
        if (Children.Count > 0) return;
        // Явно указываем ShowHidden: у record struct new T() обнуляет поля,
        // значения по умолчанию конструктора не применяются.
        var dirs = fs.ListDirectory(Path, new DirectoryListOptions(ShowHidden: true))
            .Where(e => e.IsDirectory && !e.IsParent)
            .ToList();
        Children = dirs
            .Select(d => new DirectoryTreeNode(d.FullPath))
            .ToList();
        HasChildren = Children.Count > 0;
    }

    /// <summary>Полный путь предка-каталога или null, если путь не найден в дереве.</summary>
    public static DirectoryTreeNode? FindAncestor(IReadOnlyList<DirectoryTreeNode> roots, string path)
    {
        foreach (var root in roots)
        {
            var found = FindIn(root, path);
            if (found is not null) return found;
        }
        return null;
    }

    /// <summary>Ищет узел с точным путём в поддереве.</summary>
    private static DirectoryTreeNode? FindIn(DirectoryTreeNode node, string path)
    {
        if (string.Equals(node.Path, path, StringComparison.Ordinal)) return node;
        foreach (var child in node.Children)
        {
            var found = FindIn(child, path);
            if (found is not null) return found;
        }
        return null;
    }
}

/// <summary>
/// Модель дерева каталогов: корни (диски/точки монтирования) с ленивой
/// загрузкой подкаталогов. Используется деревом навигации (Ctrl+B).
/// </summary>
public sealed class DirectoryTreeModel
{
    private readonly IFileSystem _fs;

    /// <summary>Создаёт модель дерева над указанной файловой системой.</summary>
    public DirectoryTreeModel(IFileSystem fs)
    {
        _fs = fs;
        Roots = _fs.GetRoots()
            .Select(r => new DirectoryTreeNode(r, isRoot: true))
            .ToList();
    }

    /// <summary>Корневые узлы (диски Windows / точки монтирования Linux).</summary>
    public IReadOnlyList<DirectoryTreeNode> Roots { get; }

    /// <summary>Строит дерево от указанного каталога вверх до корня диска,
    /// затем лениво заполняет ветку до целевого пути.</summary>
    /// <returns>Целевой узел или null, если путь недоступен.</returns>
    public DirectoryTreeNode? Reveal(string path)
    {
        var full = Normalize(path);
        // Поднимаемся вверх, собирая цепочку предков
        var chain = new List<string>();
        var current = full;
        while (!string.IsNullOrEmpty(current))
        {
            chain.Add(current);
            var parent = ParentOf(current);
            if (parent is null || string.Equals(parent, current, StringComparison.Ordinal)) break;
            current = parent;
        }
        chain.Reverse(); // от корня к целевому пути

        // Находим или создаём корневой узел и спускаемся по цепочке
        DirectoryTreeNode? node = Roots.FirstOrDefault(r =>
            string.Equals(r.Path, chain[0], StringComparison.Ordinal));
        if (node is null)
        {
            node = new DirectoryTreeNode(chain[0], isRoot: true);
        }
        for (int i = 1; i < chain.Count; i++)
        {
            node.LoadChildren(_fs);
            var child = node.Children.FirstOrDefault(c =>
                string.Equals(c.Path, chain[i], StringComparison.Ordinal));
            if (child is null) return node; // ветка недоступна — остаёмся на последнем доступном узле
            child.IsExpanded = i < chain.Count - 1;
            node = child;
        }
        return node;
    }

    /// <summary>Нормализует путь (полный путь без завершающего разделителя).</summary>
    private static string Normalize(string path)
    {
        try { return System.IO.Path.GetFullPath(path).TrimEnd(System.IO.Path.DirectorySeparatorChar); }
        catch (Exception) { return path; }
    }

    /// <summary>Родительский каталог пути или null.</summary>
    private static string? ParentOf(string path)
    {
        try
        {
            var parent = System.IO.Path.GetDirectoryName(path);
            return string.IsNullOrEmpty(parent) ? null : parent;
        }
        catch (Exception) { return null; }
    }
}