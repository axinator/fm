using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Столбцы панелей…» (Меню → Вид): порядок, видимость,
/// заголовки и ширины столбцов в стиле TC «columns file».
/// Изменения применяются сразу к раскладке и сохраняются конфигурацией.
/// </summary>
public sealed class ColumnsDialog : Window
{
    private readonly ColumnLayout _layout;
    private readonly ListBox _list;

    /// <summary>Вызывается после применения настроек (перестройка UI).</summary>
    public Action? Applied { get; set; }

    public ColumnsDialog(ColumnLayout layout)
    {
        _layout = layout;

        Title = "Столбцы панелей";
        Width = 460;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _list = new ListBox { MinHeight = 240 };
        RebuildList();

        var up = new Button { Content = "↑", MinWidth = 36 };
        ToolTip.SetTip(up, "Выше");
        up.Click += (_, _) => MoveSelected(-1);
        var down = new Button { Content = "↓", MinWidth = 36 };
        ToolTip.SetTip(down, "Ниже");
        down.Click += (_, _) => MoveSelected(+1);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var ok = new Button { Content = "ОК", IsDefault = true, MinWidth = 80 };
        ok.Click += (_, _) => { Applied?.Invoke(); Close(); };
        var cancel = new Button { Content = "Отмена", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var body = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
        body.Children.Add(new TextBlock
        {
            Text = "Порядок, видимость и заголовки столбцов панелей:",
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });
        body.Children.Add(_list);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        controls.Children.Add(up);
        controls.Children.Add(down);
        body.Children.Add(controls);
        body.Children.Add(buttons);
        Content = body;
    }

    /// <summary>Перestraивает список столбцов из текущей раскладки.</summary>
    private void RebuildList()
    {
        _list.ItemsSource = null;
        foreach (var col in _layout.Columns)
        {
            var check = new CheckBox
            {
                Content = $"{col.Title} ({col.Kind})",
                IsChecked = col.Visible,
                Tag = col,
            };
            check.IsCheckedChanged += (_, _) =>
            {
                _layout.SetVisible(col.Kind, check.IsChecked == true);
                RebuildList();
                Applied?.Invoke();
            };
            _list.Items.Add(check);
        }
        _list.SelectedIndex = 0;
    }

    /// <summary>Перемещает выбранный столбец на step позиций и перестраивает список.</summary>
    private void MoveSelected(int step)
    {
        if (_list.SelectedItem is not CheckBox { Tag: ColumnModel col }) return;
        _layout.Move(col.Kind, step);
        RebuildList();
        Applied?.Invoke();
    }
}