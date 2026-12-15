namespace FiFM.Core;

/// <summary>
/// Плоское представление дерева каталогов (PNL-13 / PERF-01):
/// список строк с глубиной вложенности вместо вложенных expander-ов.
/// Раскрытие узла добавляет его детей сразу после него — список
/// остаётся плоским и виртуализуемым.
/// </summary>
public static class DirectoryTreeFlattener
{
    /// <summary>
    /// Плоская строка дерева: узел и его глубина (корень — 0).
    /// </summary>
    public sealed record FlatRow(DirectoryTreeNode Node, int Depth);

    /// <summary>
    /// Выравнивает корни и раскрытых детей в плоский список.
    /// </summary>
    public static List<FlatRow> Flatten(IReadOnlyList<DirectoryTreeNode> roots)
    {
        var rows = new List<FlatRow>();
        foreach (var root in roots)
            Walk(root, 0, rows);
        return rows;
    }

    /// <summary>
    /// Возвращает индекс строки, на которой должен появиться раскрытый
    /// родитель (следующая строка после самого родителя), или -1.
    /// </summary>
    public static int ChildInsertIndex(List<FlatRow> rows, DirectoryTreeNode parent)
    {
        for (int i = 0; i < rows.Count; i++)
            if (ReferenceEquals(rows[i].Node, parent))
                return i + 1;
        return -1;
    }

    /// <summary>
    /// Раскрывает <paramref name="parent"/>: вставляет его детей в плоский
    /// список сразу после родителя. Повторное раскрытие не дублирует строки.
    /// </summary>
    public static void Toggle(List<FlatRow> rows, DirectoryTreeNode parent, IFileSystem fs)
    {
        var index = ChildInsertIndex(rows, parent);
        if (index < 0) return;
        parent.LoadChildren(fs);
        var parentDepth = rows[index - 1].Depth;
        parent.IsExpanded = !parent.IsExpanded;

        if (!parent.IsExpanded)
        {
            // Сворачивание: удаляем всех потомков сразу после родителя
            int end = index;
            while (end < rows.Count && rows[end].Depth > parentDepth) end++;
            if (end > index) rows.RemoveRange(index, end - index);
            return;
        }

        var depth = parentDepth + 1;
        var children = parent.Children.Select(c => new FlatRow(c, depth)).ToList();
        rows.InsertRange(index, children);
    }

    private static void Walk(DirectoryTreeNode node, int depth, List<FlatRow> rows)
    {
        rows.Add(new FlatRow(node, depth));
        if (!node.IsExpanded) return;
        foreach (var child in node.Children)
            Walk(child, depth + 1, rows);
    }
}
