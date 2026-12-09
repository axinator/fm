using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Палитра пользовательских команд (CMD-03, F12): список команд из
/// конфигурации, запуск выбранной, добавление/изменение/удаление.
/// Команды выполняются как внешние в текущем каталоге активной панели;
/// шаблон раскрывается плейсхолдерами CMD-06 (%p, %f, %n, %e).
/// </summary>
public sealed class CommandPaletteDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly List<UserCommandEntry> _items;
    private readonly ListBox _list = new();
    private readonly TextBox _output = new()
    {
        IsReadOnly = true,
        Height = 130,
        AcceptsReturn = true,
        FontFamily = UiHelpers.MonoFont,
    };

    /// <summary>Создаёт палитру команд для указанной модели представления.</summary>
    public CommandPaletteDialog(MainViewModel vm)
    {
        _vm = vm;
        _items = vm.Config.UserCommands;

        Title = "Палитра команд (F12)";
        MinWidth = 520;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _list.MinHeight = 160;
        _list.DoubleTapped += (_, _) => RunSelected();
        _list.KeyDown += OnListKeyDown;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                MakeButton("Выполнить (Enter)", true, RunSelected),
                MakeButton("Добавить…", false, AddAsync),
                MakeButton("Изменить…", false, EditAsync),
                MakeButton("Удалить", false, Delete),
                MakeButton("Закрыть", false, Close),
            },
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = "Команды (шаблон раскрывается: %p — каталог, %f — файл, %n — имя, %e — расширение):" },
                _list,
                _output,
                buttons,
            },
        };

        RefreshList();
    }

    /// <summary>Обновляет список команд в палитре.</summary>
    private void RefreshList()
    {
        var selected = _list.SelectedIndex;
        _list.Items.Clear();
        foreach (var item in _items)
            _list.Items.Add(new ListBoxItem { Content = $"{item.Name} — {item.Template}", Tag = item });
        if (selected >= 0 && selected < _items.Count) _list.SelectedIndex = selected;
        else if (_items.Count > 0) _list.SelectedIndex = 0;
    }

    private UserCommandEntry? Selected() => _list.SelectedItem is ListBoxItem { Tag: UserCommandEntry entry } ? entry : null;

    private void OnListKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter)
        {
            RunSelected();
            e.Handled = true;
        }
    }

    /// <summary>Выполняет выбранную команду и показывает вывод в области вывода.</summary>
    private void RunSelected()
    {
        var entry = Selected();
        if (entry is null) return;

        var (directory, file) = _vm.CommandContext();
        var command = CommandPlaceholders.Expand(entry.Template, directory, file);

        var output = new System.Text.StringBuilder();
        output.AppendLine($"> {command}");
        var result = CommandShell.ExecuteExternal(command, directory);
        foreach (var line in result.Output) output.AppendLine(line);
        if (result.ExitCode != 0) output.AppendLine($"[код возврата: {result.ExitCode}]");
        _output.Text = output.ToString();
    }

    /// <summary>Добавляет новую команду через диалог редактирования.</summary>
    private async void AddAsync()
    {
        var dialog = new CommandEditDialog(null, null);
        await dialog.ShowDialog(this);
        if (dialog.Result is { } entry)
        {
            _items.Add(entry);
            _vm.CaptureConfig();
            RefreshList();
            _list.SelectedIndex = _items.Count - 1;
        }
    }

    /// <summary>Изменяет выбранную команду через диалог редактирования.</summary>
    private async void EditAsync()
    {
        var entry = Selected();
        if (entry is null) return;

        var dialog = new CommandEditDialog(entry.Name, entry.Template);
        await dialog.ShowDialog(this);
        if (dialog.Result is { } updated)
        {
            entry.Name = updated.Name;
            entry.Template = updated.Template;
            _vm.CaptureConfig();
            RefreshList();
        }
    }

    /// <summary>Удаляет выбранную команду (с подтверждением).</summary>
    private async void Delete()
    {
        var entry = Selected();
        if (entry is null) return;
        if (!await UiHelpers.ConfirmRelativeTo(this, "Удаление команды",
                $"Удалить команду «{entry.Name}»?")) return;

        _items.Remove(entry);
        _vm.CaptureConfig();
        RefreshList();
    }

    private static Button MakeButton(string text, bool accent, Action onClick)
    {
        var button = new Button { Content = text, Command = new RelayCommand(onClick) };
        if (accent) button.Classes.Add("accent");
        return button;
    }
}

/// <summary>
/// Диалог редактирования пользовательской команды (CMD-03):
/// имя и шаблон с плейсхолдерами; результат — в свойстве <see cref="Result"/>.
/// </summary>
public sealed class CommandEditDialog : Window
{
    private readonly TextBox _name = new();
    private readonly TextBox _template = new() { FontFamily = UiHelpers.MonoFont };

    /// <summary>Результат редактирования; null — отмена.</summary>
    public UserCommandEntry? Result { get; private set; }

    /// <summary>Создаёт диалог; initialName/initialTemplate — начальные значения.</summary>
    public CommandEditDialog(string? initialName, string? initialTemplate)
    {
        Title = initialName is null ? "Новая команда" : "Изменить команду";
        MinWidth = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _name.Text = initialName ?? string.Empty;
        _template.Text = initialTemplate ?? string.Empty;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            Children =
            {
                new Button { Content = "ОК", Command = new RelayCommand(Ok) },
                new Button { Content = "Отмена", Command = new RelayCommand(Close) },
            },
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = "Имя:" },
                _name,
                new TextBlock { Text = "Команда (плейсхолдеры: %p — каталог, %f — файл, %n — имя файла, %e — расширение):" },
                _template,
                buttons,
            },
        };
    }

    private void Ok()
    {
        var name = _name.Text?.Trim();
        var template = _template.Text?.Trim();
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(template)) return;

        Result = new UserCommandEntry { Name = name, Template = template };
        Close();
    }
}