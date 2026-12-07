using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Подсветка имён…» (Меню → Вид): правила подсветки файлов
/// в стиле TC/MC «filehighlight» — маска/regex, тип элемента, цвет.
/// Правила редактируются в копии и применяются по нажатию «ОК».
/// </summary>
public sealed class HighlightRulesDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly List<HighlightRule> _rules;
    private readonly ListBox _list;

    /// <summary>Вызывается после успешного применения правил.</summary>
    public Action? Applied { get; set; }

    public HighlightRulesDialog(MainViewModel vm)
    {
        _vm = vm;
        // Работаем с копией правил: «Отмена» не изменяет конфигурацию
        _rules = vm.Config.HighlightRules.Select(r => r.Clone()).ToList();

        Title = "Подсветка имён";
        Width = 560;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _list = new ListBox { MinHeight = 260 };
        RebuildList();

        var add = new Button { Content = "Добавить", MinWidth = 90 };
        add.Click += (_, _) => { _rules.Add(new HighlightRule { Pattern = "*", Color = "#008000" }); RebuildList(); };
        var remove = new Button { Content = "Удалить", MinWidth = 90 };
        remove.Click += (_, _) =>
        {
            if (_list.SelectedItem is HighlightRule rule)
            {
                _rules.Remove(rule);
                RebuildList();
            }
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var ok = new Button { Content = "ОК", IsDefault = true, MinWidth = 80 };
        ok.Click += (_, _) => Apply();
        var cancel = new Button { Content = "Отмена", IsCancel = true, MinWidth = 80 };
        cancel.Click += (_, _) => Close();
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);

        var body = new StackPanel { Spacing = 8, Margin = new Thickness(14) };
        body.Children.Add(new TextBlock
        {
            Text = "Правила применяются по порядку; первое совпавшее правило задаёт цвет. " +
                   "Пустая маска и пустое regex — правило игнорируется.",
            TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(_list);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        controls.Children.Add(add);
        controls.Children.Add(remove);
        body.Children.Add(controls);
        body.Children.Add(buttons);
        Content = body;
    }

    /// <summary>Перestraивает список правил с полями редактирования.</summary>
    private void RebuildList()
    {
        _list.ItemsSource = null;
        foreach (var rule in _rules)
        {
            var pattern = new TextBox { Text = rule.Pattern, PlaceholderText = "Маска (*.txt)", Width = 130 };
            pattern.TextChanged += (_, _) => rule.Pattern = pattern.Text;

            var regex = new TextBox { Text = rule.RegexPattern, PlaceholderText = "Regex", Width = 130 };
            regex.TextChanged += (_, _) => rule.RegexPattern = regex.Text;

            var target = new ComboBox { Width = 120, SelectedIndex = (int)rule.Target };
            target.Items.Add("Файлы и папки");
            target.Items.Add("Только файлы");
            target.Items.Add("Только папки");
            target.SelectionChanged += (_, _) => rule.Target = (HighlightTarget)target.SelectedIndex;

            var color = new TextBox { Text = rule.Color, PlaceholderText = "#RRGGBB", Width = 90 };
            color.TextChanged += (_, _) => rule.Color = color.Text;

            var preview = new Border
            {
                Width = 22,
                Height = 22,
                Background = Color.TryParse(rule.Color, out var c)
                    ? new SolidColorBrush(c) : Brushes.Gray,
            };

            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            row.Children.Add(pattern);
            row.Children.Add(regex);
            row.Children.Add(target);
            row.Children.Add(color);
            row.Children.Add(preview);

            var item = new ListBoxItem { Content = row, Tag = rule };
            _list.Items.Add(item);
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    /// <summary>Сохраняет правила в конфигурацию и сообщает окну о применении.</summary>
    private void Apply()
    {
        _vm.Config.HighlightRules = _rules;
        Applied?.Invoke();
        Close();
    }
}