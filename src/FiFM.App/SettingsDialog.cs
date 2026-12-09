using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог настроек приложения (F9 / Меню → Настройки) в стиле TC:
/// скрытые файлы, подтверждение удаления, сортировка панелей.
/// Изменения применяются и сохраняются только по нажатию «ОК».
/// </summary>
public sealed class SettingsDialog : Window
{
    private readonly MainViewModel _vm;

    private readonly CheckBox _showHidden;
    private readonly CheckBox _confirmDelete;
    private readonly CheckBox _useRecycleBin;
    private readonly ComboBox _theme;
    private readonly ComboBox _leftSort;
    private readonly CheckBox _leftDescending;
    private readonly ComboBox _rightSort;
    private readonly CheckBox _rightDescending;
    private readonly TextBlock _status;

    /// <summary>Вызывается после успешного применения настроек (для обновления UI окна).</summary>
    public Action? Applied { get; set; }

    /// <summary>Варианты темы оформления: «имя в UI → значение».</summary>
    private static readonly (AppTheme Theme, string Title)[] Themes =
    [
        (AppTheme.System, "Системная"),
        (AppTheme.Light, "Светлая"),
        (AppTheme.Dark, "Тёмная"),
    ];

    /// <summary>Пара «столбец сортировки → отображаемое имя».</summary>
    private static readonly (SortColumn Column, string Title)[] SortColumns =
    [
        (SortColumn.Name, "Имя"),
        (SortColumn.Size, "Размер"),
        (SortColumn.Modified, "Дата изменения"),
        (SortColumn.Extension, "Расширение"),
    ];

    public SettingsDialog(MainViewModel vm)
    {
        _vm = vm;

        // Инициализация элементами из текущей конфигурации
        _showHidden = new CheckBox { Content = "Показывать скрытые файлы", IsChecked = vm.Config.ShowHidden };
        _confirmDelete = new CheckBox { Content = "Спрашивать подтверждение удаления (F8)", IsChecked = vm.Config.ConfirmDelete };
        _useRecycleBin = new CheckBox { Content = "Удалять в корзину (если поддерживается)", IsChecked = vm.Config.UseRecycleBin };
        _theme = ThemeCombo(vm.Config.Theme);
        _leftSort = SortCombo(vm.Config.Left.SortColumn);
        _leftDescending = new CheckBox { Content = "По убыванию", IsChecked = vm.Config.Left.SortDescending };
        _rightSort = SortCombo(vm.Config.Right.SortColumn);
        _rightDescending = new CheckBox { Content = "По убыванию", IsChecked = vm.Config.Right.SortDescending };
        _status = new TextBlock();

        Title = "Настройки (F9)";
        Width = 440;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var body = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        body.Children.Add(new TextBlock { Text = "Панели", FontWeight = Avalonia.Media.FontWeight.Bold });
        body.Children.Add(_showHidden);
        body.Children.Add(PanelSettings("Левая панель", _leftSort, _leftDescending));
        body.Children.Add(PanelSettings("Правая панель", _rightSort, _rightDescending));
        body.Children.Add(new TextBlock { Text = "Оформление", FontWeight = Avalonia.Media.FontWeight.Bold });
        var themeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        themeRow.Children.Add(new TextBlock { Text = "Тема интерфейса:", VerticalAlignment = VerticalAlignment.Center });
        themeRow.Children.Add(_theme);
        body.Children.Add(themeRow);
        body.Children.Add(new TextBlock { Text = "Операции", FontWeight = Avalonia.Media.FontWeight.Bold });
        body.Children.Add(_confirmDelete);
        body.Children.Add(_useRecycleBin);
        body.Children.Add(_status);
        body.Children.Add(Buttons());
        Content = body;
    }

    /// <summary>Создаёт выпадающий список вариантов темы.</summary>
    private static ComboBox ThemeCombo(AppTheme current)
    {
        var combo = new ComboBox { MinWidth = 160 };
        foreach (var (_, title) in Themes) combo.Items.Add(title);
        combo.SelectedIndex = Array.FindIndex(Themes, t => t.Theme == current);
        if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
        return combo;
    }

    /// <summary>Блок настроек сортировки одной панели.</summary>
    private static StackPanel PanelSettings(string header, ComboBox sort, CheckBox descending)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(12, 0, 0, 0) };
        panel.Children.Add(new TextBlock { Text = header, FontWeight = Avalonia.Media.FontWeight.SemiBold });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row.Children.Add(new TextBlock { Text = "Сортировать по:", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(sort);
        row.Children.Add(descending);
        panel.Children.Add(row);
        return panel;
    }

    /// <summary>Создаёт выпадающий список столбцов сортировки.</summary>
    private static ComboBox SortCombo(SortColumn current)
    {
        var combo = new ComboBox { MinWidth = 160 };
        foreach (var (_, title) in SortColumns) combo.Items.Add(title);
        combo.SelectedIndex = Array.FindIndex(SortColumns, c => c.Column == current);
        if (combo.SelectedIndex < 0) combo.SelectedIndex = 0;
        return combo;
    }

    /// <summary>Кнопки «ОК» / «Отмена».</summary>
    private Control Buttons()
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var ok = new Button { Content = "ОК", IsDefault = true };
        ok.Click += async (_, _) => await ApplyAsync();
        var cancel = new Button { Content = "Отмена", IsCancel = true };
        cancel.Click += (_, _) => Close();

        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        return buttons;
    }

    /// <summary>Применяет настройки с предупреждением при отключении подтверждения удаления (SEC-03).</summary>
    private async Task ApplyAsync()
    {
        // SEC-03: отключение подтверждения удаления — только с явным предупреждением о риске
        if (_confirmDelete.IsChecked == false && _vm.Config.ConfirmDelete)
        {
            var agreed = await UiHelpers.Confirm("Отключение подтверждения удаления",
                DangerConfirmations.DisableDeleteConfirmWarning());
            if (!agreed)
                _confirmDelete.IsChecked = true; // отказ — откатываем, остальные настройки применяем
        }

        Apply();
    }

    /// <summary>Применяет настройки к панелям и сохраняет конфигурацию.</summary>
    private void Apply()
    {
        _vm.Config.ShowHidden = _showHidden.IsChecked == true;
        _vm.Config.ConfirmDelete = _confirmDelete.IsChecked == true;
        _vm.Config.UseRecycleBin = _useRecycleBin.IsChecked == true;
        _vm.Config.Theme = Themes[_theme.SelectedIndex].Theme;
        _vm.Config.Left.SortColumn = SortColumns[_leftSort.SelectedIndex].Column;
        _vm.Config.Left.SortDescending = _leftDescending.IsChecked == true;
        _vm.Config.Right.SortColumn = SortColumns[_rightSort.SelectedIndex].Column;
        _vm.Config.Right.SortDescending = _rightDescending.IsChecked == true;

        // Применяем к живым панелям
        _vm.Left.ShowHidden = _vm.Config.ShowHidden;
        _vm.Right.ShowHidden = _vm.Config.ShowHidden;
        _vm.Left.SortColumn = _vm.Config.Left.SortColumn;
        _vm.Left.SortDirection = _vm.Config.Left.SortDescending ? SortDirection.Descending : SortDirection.Ascending;
        _vm.Right.SortColumn = _vm.Config.Right.SortColumn;
        _vm.Right.SortDirection = _vm.Config.Right.SortDescending ? SortDirection.Descending : SortDirection.Ascending;

        // Тема применяется сразу при нажатии «ОК»
        ThemeHelper.Apply(_vm.Config.Theme);

        // Сохраняем (пути панелей захватываются внутри CaptureConfig)
        _vm.CaptureConfig();

        _status.Text = "Настройки применены и сохранены.";
        Applied?.Invoke();
        Close();
    }
}
