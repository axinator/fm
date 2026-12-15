using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Открыть с помощью» (CMD-07): список внешних инструментов
/// (подпись + шаблон запуска с плейсхолдерами CMD-06), добавление/изменение/
/// удаление/перемещение; запуск выбранного инструмента для выделенного файла.
/// </summary>
public sealed class ExternalToolsDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly ExternalToolsService _service;
    private readonly ListBox _list;

    public ExternalToolsDialog(MainViewModel vm)
    {
        _vm = vm;
        _service = new ExternalToolsService(new SystemProcessStarter(), vm.Config.ExternalTools);

        Title = "Открыть с помощью";
        Width = 480;
        Height = 420;

        _list = new ListBox { Margin = new Thickness(0, 0, 0, 8) };
        Refresh();

        var content = new DockPanel { Margin = new Thickness(12) };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        foreach (var (text, action) in new (string, Action)[]
        {
            ("Открыть", OpenSelected),
            ("Добавить…", AddAsync),
            ("Изменить…", EditAsync),
            ("Удалить", () => { if (_list.SelectedIndex >= 0) { _service.RemoveAt(_list.SelectedIndex); _list.SelectedIndex = -1; Refresh(); } }),
            ("Выше", () => { if (_list.SelectedIndex > 0) { var i = _list.SelectedIndex; _service.Move(i, -1); _list.SelectedIndex = i - 1; Refresh(); } }),
            ("Ниже", () => { if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _service.Count - 1) { var i = _list.SelectedIndex; _service.Move(i, 1); _list.SelectedIndex = i + 1; Refresh(); } }),
        })
        {
            var button = MakeButton(text, action);
            buttons.Children.Add(button);
        }
        DockPanel.SetDock(buttons, Dock.Bottom);
        content.Children.Add(buttons);

        var okButton = MakeButton("Готово", SaveAndClose);
        DockPanel.SetDock(okButton, Dock.Bottom);
        content.Children.Add(okButton);
        content.Children.Add(_list);

        Content = content;
    }

    private void Refresh()
    {
        var selected = _list.SelectedIndex;
        _list.Items.Clear();
        foreach (var tool in _service.Tools)
            _list.Items.Add(new ListBoxItem { Content = $"{tool.Name}  —  {tool.Template}", Tag = tool });
        if (selected >= 0 && selected < _service.Count) _list.SelectedIndex = selected;
    }

    private void OpenSelected()
    {
        if (_list.SelectedIndex < 0) { _vm.Active.StatusText = "Выберите инструмент"; return; }
        var (directory, selectedFile) = _vm.CommandContext();
        try
        {
            _service.Launch(_list.SelectedIndex, directory, selectedFile);
        }
        catch (Exception ex)
        {
            _vm.Active.StatusText = $"Запуск не удался: {ex.Message}";
            return;
        }
        _vm.Active.StatusText = $"Запущено: {_service.Tools[_list.SelectedIndex].Name}";
    }

    private async void AddAsync()
    {
        var input = await AskEntry(null, null);
        if (input is null) return;
        try { _service.Add(input.Name, input.Template); }
        catch (Exception ex) { _vm.Active.StatusText = ex.Message; return; }
        Refresh();
        _list.SelectedIndex = _service.Count - 1;
    }

    private async void EditAsync()
    {
        if (_list.SelectedIndex < 0) return;
        var tool = _service.Tools[_list.SelectedIndex];
        var input = await AskEntry(tool.Name, tool.Template);
        if (input is null) return;
        try { _service.Update(_list.SelectedIndex, input.Name, input.Template); }
        catch (Exception ex) { _vm.Active.StatusText = ex.Message; return; }
        Refresh();
    }

    private void SaveAndClose()
    {
        _vm.Config.ExternalTools.Clear();
        _vm.Config.ExternalTools.AddRange(_service.Tools.Select(t => t.Clone()));
        _vm.CaptureConfig();
        Close();
    }

    private static async Task<ButtonBarInput?> AskEntry(string? name, string? template)
    {
        name = await UiHelpers.AskText("Инструмент", "Подпись:", name ?? "");
        if (string.IsNullOrWhiteSpace(name)) return null;
        template = await UiHelpers.AskText("Инструмент", "Команда (%p, %f, %n, %e):", template ?? "");
        if (string.IsNullOrWhiteSpace(template)) return null;
        return new ButtonBarInput(name.Trim(), template.Trim(), "");
    }

    private static Button MakeButton(string text, Action onClick) => new() { Content = text, Command = new RelayCommand(onClick) };
}