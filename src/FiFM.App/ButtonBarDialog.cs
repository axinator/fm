using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Панель кнопок пользователя (CMD-04): горизонтальный ряд кнопок из
/// конфигурации (config.json → ButtonBar). Кнопка раскрывает шаблон
/// плейсхолдерами активной панели (CMD-06) и выполняет команду
/// через <see cref="MainViewModel.ExecuteCommand"/>.
/// </summary>
public sealed class UserButtonBarPanel : StackPanel
{
    private readonly MainViewModel _vm;

    /// <summary>Создаёт панель кнопок; кнопки строятся из конфигурации.</summary>
    public UserButtonBarPanel(MainViewModel vm)
    {
        _vm = vm;
        Orientation = Orientation.Horizontal;
        Spacing = 6;
        Margin = new Thickness(0, 0, 0, 6);
        Rebuild();
    }

    /// <summary>Перестраивает кнопки из актуальной конфигурации.</summary>
    public void Rebuild()
    {
        Children.Clear();
        foreach (var entry in _vm.Config.ButtonBar)
        {
            var button = new Button
            {
                Content = entry.Name,
                Command = new RelayCommand(() => Run(entry)),
            };
            if (!string.IsNullOrEmpty(entry.ToolTip)) ToolTip.SetTip(button, entry.ToolTip);
            Children.Add(button);
        }
    }

    /// <summary>Выполняет команду кнопки в контексте активной панели.</summary>
    private void Run(ButtonBarEntry entry)
    {
        var (directory, file) = _vm.CommandContext();
        var command = CommandPlaceholders.Expand(entry.Template, directory, file);
        var result = _vm.ExecuteCommand(command);
        _vm.Active.StatusText = string.IsNullOrEmpty(result.Text)
            ? $"> {command}"
            : $"> {command} → {result.Output.Count} строк(и), код {result.ExitCode}";
    }
}

/// <summary>Результат ввода кнопки (CMD-04): подпись, команда, подсказка.</summary>
public sealed record ButtonBarInput(string Name, string Template, string ToolTip);

/// <summary>
/// Диалог настройки панели кнопок (CMD-04): список кнопок, добавление,
/// изменение, удаление и перемещение; результат сохраняется в конфигурацию.
/// </summary>
public sealed class ButtonBarDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly ButtonBarService _service;
    private readonly ListBox _list = new();

    /// <summary>Создаёт диалог настройки панели кнопок.</summary>
    public ButtonBarDialog(MainViewModel vm)
    {
        _vm = vm;
        _service = new ButtonBarService(vm.Config.ButtonBar);

        Title = "Панель кнопок";
        MinWidth = 560;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _list.MinHeight = 150;

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 8, 0, 0),
            Children =
            {
                MakeButton("Добавить…", AddAsync),
                MakeButton("Изменить…", EditAsync),
                MakeButton("Удалить", Delete),
                MakeButton("Выше", () => MoveSelected(-1)),
                MakeButton("Ниже", () => MoveSelected(1)),
                MakeButton("Готово", SaveAndClose),
            },
        };

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = $"Кнопки панели (до {ButtonBarService.MaxButtons}; шаблон: %p — каталог, %f — файл, %n — имя, %e — расширение):" },
                _list,
                buttons,
            },
        };

        RefreshList();
    }

    private void RefreshList()
    {
        var selected = _list.SelectedIndex;
        _list.Items.Clear();
        foreach (var (entry, index) in _service.Entries.Select((e, i) => (e, i)))
            _list.Items.Add(new ListBoxItem { Content = $"{index + 1}. {entry.Name} — {entry.Template}", Tag = index });
        if (selected >= 0 && selected < _service.Count) _list.SelectedIndex = selected;
        else if (_service.Count > 0) _list.SelectedIndex = 0;
    }

    private int Selected() => _list.SelectedItem is ListBoxItem { Tag: int index } ? index : -1;

    private async void AddAsync()
    {
        try
        {
            var entry = await AskEntry(null, null, null);
            if (entry is not null) _service.Add(entry.Name, entry.Template, entry.ToolTip);
        }
        catch (InvalidOperationException ex) { _vm.Active.StatusText = ex.Message; }
        RefreshList();
    }

    private async void EditAsync()
    {
        var index = Selected();
        if (index < 0) return;
        var current = _service.Entries[index];
        var entry = await AskEntry(current.Name, current.Template, current.ToolTip);
        if (entry is not null) _service.Update(index, entry.Name, entry.Template, entry.ToolTip);
        RefreshList();
    }

    private void Delete()
    {
        var index = Selected();
        if (index >= 0) _service.RemoveAt(index);
        RefreshList();
    }

    private void MoveSelected(int shift)
    {
        var index = Selected();
        if (index < 0) return;
        _service.Move(index, shift);
        _list.SelectedIndex = index + shift;
        RefreshList();
    }

    private void SaveAndClose()
    {
        _vm.Config.ButtonBar.Clear();
        _vm.Config.ButtonBar.AddRange(_service.Entries.Select(e => e.Clone()));
        _vm.CaptureConfig();
        Close();
    }

    private static async Task<ButtonBarInput?> AskEntry(string? name, string? template, string? toolTip)
    {
        name = await UiHelpers.AskText("Кнопка панели", "Подпись кнопки:", name ?? "");
        if (string.IsNullOrWhiteSpace(name)) return null;
        template = await UiHelpers.AskText("Кнопка панели", "Команда (%p, %f, %n, %e):", template ?? "");
        if (string.IsNullOrWhiteSpace(template)) return null;
        toolTip = await UiHelpers.AskText("Кнопка панели", "Подсказка (необязательно):", toolTip ?? "");
        return new ButtonBarInput(name.Trim(), template.Trim(), toolTip);
    }

    private static Button MakeButton(string text, Action onClick) => new() { Content = text, Command = new RelayCommand(onClick) };
}