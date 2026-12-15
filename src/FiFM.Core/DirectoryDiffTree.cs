namespace FiFM.Core;

/// <summary>
/// Дерево различий двух каталогов (DIFF-03): агрегирует плоский результат
/// <see cref="DirectoryComparator.Compare"/> в иерархию каталогов со счётчиками
/// различий по уровням. Узел хранит имя, относительный путь и числа
/// «только слева / только справа / отличаются / идентичны» (включая вложенные).
/// </summary>
public sealed record DirectoryDiffNode
{
    /// <summary>Имя узла (имя каталога или файла).</summary>
    public required string Name { get; init; }

    /// <summary>Относительный путь от корня сравниваемых каталогов.</summary>
    public required string RelativePath { get; init; }

    /// <summary>Признак каталога (узел-каталог имеет детей).</summary>
    public bool IsDirectory { get; init; }

    /// <summary>Элементы только в левом каталоге (включая вложенные).</summary>
    public int OnlyLeft { get; init; }

    /// <summary>Элементы только в правом каталоге (включая вложенные).</summary>
    public int OnlyRight { get; init; }

    /// <summary>Элементы с различиями (включая вложенные).</summary>
    public int Differs { get; init; }

    /// <summary>Идентичные элементы (включая вложенные).</summary>
    public int Identical { get; init; }

    /// <summary>Дочерние узлы (только у каталогов).</summary>
    public IReadOnlyList<DirectoryDiffNode> Children { get; init; } = [];

    /// <summary>Суммарное число различий (OnlyLeft + OnlyRight + Differs).</summary>
    public int TotalDifferences => OnlyLeft + OnlyRight + Differs;

    /// <summary>Есть ли в поддереве хотя бы одно различие.</summary>
    public bool HasDifferences => TotalDifferences > 0;
}

/// <summary>
/// Результат агрегации дерева различий: два корневых узла (левый/правый каталог)
/// и сводные счётчики по всему дереву.
/// </summary>
public sealed record DirectoryDiffResult
{
    /// <summary>Корневой узел левого каталога.</summary>
    public required DirectoryDiffNode Left { get; init; }

    /// <summary>Корневой узел правого каталога.</summary>
    public required DirectoryDiffNode Right { get; init; }

    /// <summary>Всего элементов только слева.</summary>
    public int OnlyLeft { get; init; }

    /// <summary>Всего элементов только справа.</summary>
    public int OnlyRight { get; init; }

    /// <summary>Всего отличающихся элементов.</summary>
    public int Differs { get; init; }

    /// <summary>Всего идентичных элементов.</summary>
    public int Identical { get; init; }

    /// <summary>Число узлов дерева с различиями (для подсказок UI).</summary>
    public int NodesWithDifferences { get; init; }
}

/// <summary>
/// Строит дерево различий каталогов из результатов <see cref="DirectoryComparator"/>
/// (DIFF-03). Плоские <see cref="SyncDiffItem"/> группируются по относительным путям;
/// счётчики каталогов агрегируются снизу вверх (включая вложенные элементы).
/// </summary>
public sealed class DirectoryDiffTree
{
    /// <summary>
    /// Агрегирует плоский список элементов сравнения в дерево различий.
    /// </summary>
    /// <param name="items">Плоский результат <see cref="DirectoryComparator.Compare"/>.</param>
    /// <param name="leftName">Имя корневого узла левого каталога.</param>
    /// <param name="rightName">Имя корневого узла правого каталога.</param>
    public static DirectoryDiffResult Build(
        IReadOnlyList<SyncDiffItem> items,
        string leftName = "левый",
        string rightName = "правый")
    {
        var left = new DirectoryDiffNode { Name = leftName, RelativePath = string.Empty, IsDirectory = true };
        var right = new DirectoryDiffNode { Name = rightName, RelativePath = string.Empty, IsDirectory = true };
        var leftAgg = new Aggregator();
        var rightAgg = new Aggregator();

        foreach (var item in items)
        {
            AddItem(leftAgg, rightAgg, item);
        }

        var leftNode = BuildNode(leftAgg, leftName, string.Empty);
        var rightNode = BuildNode(rightAgg, rightName, string.Empty);

        // Итоговые счётчики — из корневых узлов: они уже агрегированы снизу вверх
        // (включая вложенные каталоги), в отличие от корневых агрегаторов.
        return new DirectoryDiffResult
        {
            Left = leftNode,
            Right = rightNode,
            OnlyLeft = leftNode.OnlyLeft,
            OnlyRight = rightNode.OnlyRight,
            Differs = leftNode.Differs,
            Identical = leftNode.Identical,
            NodesWithDifferences = CountNodesWithDifferences(leftNode) + CountNodesWithDifferences(rightNode),
        };
    }

    /// <summary>Число узлов дерева с хотя бы одним различием (включая корень).</summary>
    private static int CountNodesWithDifferences(DirectoryDiffNode node)
    {
        int count = node.HasDifferences ? 1 : 0;
        foreach (var child in node.Children)
            count += CountNodesWithDifferences(child);
        return count;
    }

    private sealed class Aggregator
    {
        public int OnlyLeft;
        public int OnlyRight;
        public int Differs;
        public int Identical;
        /// <summary>Агрегатор соответствует каталогу (создан при спуске по сегменту пути).</summary>
        public bool IsDirectory;
        public readonly Dictionary<string, Aggregator> Children = new(StringComparer.Ordinal);
    }

    private static void AddItem(Aggregator leftAgg, Aggregator rightAgg, SyncDiffItem item)
    {
        var segments = item.RelativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return;

        // Счётчики добавляются в агрегаторы обеих сторон: каталог-родитель
        // получает детей только с той стороны, где элемент присутствует.
        // Для файла-листа счётчик инкрементируется в агрегаторе родителя
        // (последний не-листьевой сегмент), иначе счётчик теряется.
        Aggregator leftCurrent = leftAgg;
        Aggregator rightCurrent = rightAgg;
        for (int i = 0; i < segments.Length; i++)
        {
            bool isLeaf = i == segments.Length - 1;
            if (!isLeaf)
            {
                if (!leftCurrent.Children.TryGetValue(segments[i], out var nextLeft))
                    leftCurrent.Children[segments[i]] = nextLeft = new Aggregator { IsDirectory = true };
                if (!rightCurrent.Children.TryGetValue(segments[i], out var nextRight))
                    rightCurrent.Children[segments[i]] = nextRight = new Aggregator { IsDirectory = true };
                leftCurrent = nextLeft;
                rightCurrent = nextRight;
            }
            else
            {
                // Файл-лист: счётчик в текущем агрегаторе (последний не-листьевой сегмент)
                switch (item.State)
                {
                    case SyncItemState.OnlyLeft:
                        leftCurrent.OnlyLeft++;
                        break;
                    case SyncItemState.OnlyRight:
                        rightCurrent.OnlyRight++;
                        break;
                    case SyncItemState.Differs:
                        // Отличающийся файл присутствует на обеих сторонах.
                        leftCurrent.Differs++;
                        rightCurrent.Differs++;
                        break;
                    case SyncItemState.Identical:
                        leftCurrent.Identical++;
                        rightCurrent.Identical++;
                        break;
                }
            }
        }
    }

    private static DirectoryDiffNode BuildNode(Aggregator agg, string name, string relativePath)
    {
        var children = new List<DirectoryDiffNode>();
        foreach (var (childName, childAgg) in agg.Children)
        {
            var childRel = relativePath.Length == 0 ? childName : relativePath + "/" + childName;
            children.Add(BuildNode(childAgg, childName, childRel));
        }
        children.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));

        // Агрегация счётчиков снизу вверх: родитель получает суммарные
        // значения всех потомков (иначе вложенные элементы не видны в родителе).
        int onlyLeft = agg.OnlyLeft;
        int onlyRight = agg.OnlyRight;
        int differs = agg.Differs;
        int identical = agg.Identical;
        foreach (var child in children)
        {
            onlyLeft += child.OnlyLeft;
            onlyRight += child.OnlyRight;
            differs += child.Differs;
            identical += child.Identical;
        }

        return new DirectoryDiffNode
        {
            Name = name,
            RelativePath = relativePath,
            IsDirectory = agg.IsDirectory || relativePath.Length == 0,
            OnlyLeft = onlyLeft,
            OnlyRight = onlyRight,
            Differs = differs,
            Identical = identical,
            Children = children,
        };
    }

}