using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Дерево каталогов» (Ctrl+B, стиль MC Directory Tree):
/// TreeView с ленивой загрузкой подкаталогов; двойной щелчок или кнопка
/// «Перейти» — переход активной панели в выбранный каталог.
/// </summary>
public sealed class TreeDialog : Window
{
    private readonly IFileSystem _fs;
    private readonly DirectoryTreeModel _tree;
    private readonly TreeView _view = new() { MinWidth = 460, MinHeight = 440 };

    /// <summary>Выбранный каталог или null при отмене.</summary>
    public string? SelectedPath { get; private set; }

    /// <summary>Создаёт диалог дерева над указанной ФС, раскрывая путь <paramref name="revealPath"/>.</summary>
    public TreeDialog(IFileSystem fs, string revealPath)
    {
        _fs = fs;
        _tree = new DirectoryTreeModel(fs);
        Title = "Дерево каталогов";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Иерархический шаблон: дети загружаются лениво при раскрытии узла
        _view.ItemTemplate = new FuncTreeDataTemplate<DirectoryTreeNode>(
            (node, _) => new TextBlock { Text = node.Name },
            node =>
            {
                node.LoadChildren(_fs);
                return node.Children;
            });

        foreach (var root in _tree.Roots) _view.Items.Add(root);

        // Раскрываем и выделяем ветку до активного каталога
        var node = _tree.Reveal(revealPath);
        if (node is not null)
        {
            ExpandPath(node);
            _view.SelectedItem = node;
        }

        _view.DoubleTapped += (_, _) => Confirm();

        var open = new Button { Content = "Перейти", MinWidth = 100, IsDefault = true };
        open.Click += (_, _) => Confirm();
        var cancel = new Button { Content = "Отмена", MinWidth = 100, IsCancel = true };
        cancel.Click += (_, _) => { SelectedPath = null; Close(); };

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        panel.Children.Add(_view);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        buttons.Children.Add(open);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>Загружает предков целевого узла и раскрывает их.</summary>
    private void ExpandPath(DirectoryTreeNode target)
    {
        foreach (var root in _tree.Roots)
            ExpandIn(root, target);
    }

    /// <summary>Рекурсивно раскрывает ветку, ведущую к целевому узлу.</summary>
    private bool ExpandIn(DirectoryTreeNode node, DirectoryTreeNode target)
    {
        node.LoadChildren(_fs);
        foreach (var child in node.Children)
        {
            if (ReferenceEquals(child, target))
            {
                node.IsExpanded = true;
                return true;
            }
            if (ExpandIn(child, target))
            {
                node.IsExpanded = true;
                return true;
            }
        }
        return false;
    }

    /// <summary>Закрывает диалог с выбранным каталогом.</summary>
    private void Confirm()
    {
        SelectedPath = (_view.SelectedItem as DirectoryTreeNode)?.Path;
        Close();
    }
}