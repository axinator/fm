using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Плоский вид» (PNL-03): разворачивает дерево активного каталога
/// в плоский список с отступами по глубине. Двойной щелчок по каталогу —
/// переход активной панели в него.
/// </summary>
public sealed class FlatViewDialog : Window
{
    private readonly IFileSystem _fs;
    private readonly ListBox _view = new() { MinWidth = 520, MinHeight = 440 };
    private readonly List<FlatViewService.FlatEntry> _rows = [];
    private readonly TextBox _depthBox;

    /// <summary>Строка списка с заранее вычисленным отображаемым текстом.</summary>
    private sealed record RowView(FlatViewService.FlatEntry Row, string Display);

    /// <summary>Выбранный каталог или null при отмене.</summary>
    public string? SelectedPath { get; private set; }

    /// <summary>Создаёт диалог плоского вида каталога <paramref name="path"/>.</summary>
    public FlatViewDialog(IFileSystem fs, string path, int initialDepth = FlatViewService.DefaultMaxDepth)
    {
        _fs = fs;
        Title = $"Плоский вид — {path}";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _depthBox = new TextBox { Text = initialDepth.ToString(), Width = 60, MaxLength = 2 };

        _view.PointerPressed += (_, _) => OpenSelected();

        Rebuild(path);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        buttons.Children.Add(MakeButton("Обновить", () => Rebuild(path)));
        buttons.Children.Add(MakeButton("Перейти", OpenSelected));
        var done = MakeButton("Готово", () => Close());
        buttons.Children.Add(done);

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(new TextBlock { Text = "Глубина:", VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(_depthBox);

        Content = new DockPanel
        {
            Margin = new Thickness(12),
            LastChildFill = false,
            Children =
            {
                top,
                _view,
                buttons,
            },
        };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
    }

    /// <summary>Перестраивает плоский список с учётом глубины из поля ввода.</summary>
    private void Rebuild(string path)
    {
        var depth = int.TryParse(_depthBox.Text, out var d) ? Math.Clamp(d, 0, 10) : FlatViewService.DefaultMaxDepth;
        _rows.Clear();
        _rows.AddRange(new FlatViewService(_fs).Build(path, showHidden: true, maxDepth: depth));
        _view.ItemsSource = _rows.Select(r => new RowView(r, new string(' ', r.Depth * 3) + (r.Entry.IsDirectory ? "📁 " : string.Empty) + r.Entry.Name)).ToList();
        _view.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<RowView>((v, _) => new TextBlock { Text = v.Display, FontFamily = UiHelpers.MonoFont });
    }

    /// <summary>Переход в выбранный каталог (только каталоги).</summary>
    private void OpenSelected()
    {
        if (_view.SelectedItem is not RowView row) return;
        if (row.Row.Entry is FileEntry { IsDirectory: true } dir)
        {
            SelectedPath = dir.FullPath;
            Close();
        }
    }

    private static Button MakeButton(string text, Action onClick)
    {
        var button = new Button { Content = text, MinWidth = 90 };
        button.Click += (_, _) => onClick();
        return button;
    }
}