using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Дерево каталогов» (Ctrl+B, PNL-13): плоский список с отступами
/// вместо вложенных expander-ов (PERF-01). Раскрытие узла вставляет его
/// детей сразу после родителя; двойной щелчок или кнопка «Перейти» —
/// переход активной панели в выбранный каталог.
/// </summary>
public sealed class TreeDialog : Window
{
    private readonly IFileSystem _fs;
    private readonly DirectoryTreeModel _tree;
    private readonly ListBox _view = new() { MinWidth = 460, MinHeight = 440 };
    private readonly List<DirectoryTreeFlattener.FlatRow> _rows;
    /// <summary>Выбранный каталог или null при отмене.</summary>
    public string? SelectedPath { get; private set; }

    /// <summary>Создаёт диалог дерева над указанной ФС, раскрывая путь <paramref name="revealPath"/>.</summary>
    public TreeDialog(IFileSystem fs, string revealPath)
    {
        _fs = fs;
        _tree = new DirectoryTreeModel(fs);
        _rows = DirectoryTreeFlattener.Flatten(_tree.Roots);
        Title = "Дерево каталогов";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Раскрываем ветку до активного каталога и пересобираем плоский список
        var target = _tree.Reveal(revealPath);
        if (target is not null)
        {
            ExpandIn(target);
            Rebuild();
        }
        _view.ItemsSource = _rows;

        // Шаблон строки: кнопка раскрытия (если есть дети) + отступ по глубине + имя
        _view.ItemTemplate = new FuncDataTemplate<DirectoryTreeFlattener.FlatRow>((row, _) =>
        {
            var toggle = new Button
            {
                Content = row.Node.IsExpanded ? "▾" : "▸",
                Classes = { "TreeToggle" },
                MinWidth = 22,
                Padding = new Thickness(0),
            };
            var depth = new Border { Width = row.Depth * 16 };
            toggle.Click += (_, _) =>
            {
                var selected = _view.SelectedItem;
                DirectoryTreeFlattener.Toggle(_rows, row.Node, _fs);
                _view.ItemsSource = null;
                _view.ItemsSource = _rows;
                if (selected is DirectoryTreeFlattener.FlatRow sel)
                    _view.SelectedItem = _rows.FirstOrDefault(r => ReferenceEquals(r.Node, sel.Node));
            };
            return new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { toggle, depth, new TextBlock { Text = row.Node.Name } },
            };
        });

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

    /// <summary>Раскрывает цепочку предков всех корней (ленивая загрузка).</summary>
    private void ExpandIn(DirectoryTreeNode target)
    {
        foreach (var root in _tree.Roots)
            ExpandBranch(root, target);
    }

    /// <summary>Рекурсивно раскрывает ветку, ведущую к целевому узлу.</summary>
    private bool ExpandBranch(DirectoryTreeNode node, DirectoryTreeNode target)
    {
        node.LoadChildren(_fs);
        foreach (var child in node.Children)
        {
            if (ReferenceEquals(child, target))
            {
                node.IsExpanded = true;
                return true;
            }
            if (ExpandBranch(child, target))
            {
                node.IsExpanded = true;
                return true;
            }
        }
        return false;
    }

    /// <summary>Пересобирает плоский список строк из дерева.</summary>
    private void Rebuild()
    {
        _rows.Clear();
        _rows.AddRange(DirectoryTreeFlattener.Flatten(_tree.Roots));
    }

    /// <summary>Закрывает диалог с выбранным каталогом.</summary>
    private void Confirm()
    {
        SelectedPath = (_view.SelectedItem as DirectoryTreeFlattener.FlatRow)?.Node.Path;
        Close();
    }
}