using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Горячий список» (Ctrl+T, стиль MC Hotlist):
/// добавление/удаление каталогов и переход по двойному щелчку.
/// Список сохраняется в конфигурации (AppConfig.HotlistJson).
/// </summary>
public sealed class HotlistDialog : Window
{
    private readonly HotlistService _service;
    private readonly ListBox _list = new() { MinWidth = 420, MinHeight = 320 };

    /// <summary>Выбранный каталог или null при отмене.</summary>
    public string? SelectedPath { get; private set; }

    /// <summary>Создаёт диалог hotlist над указанным сервисом.</summary>
    public HotlistDialog(HotlistService service)
    {
        _service = service;
        Title = "Горячий список (Hotlist)";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        RefreshList();
        _list.DoubleTapped += (_, _) => Confirm();

        var add = new Button { Content = "Добавить…", MinWidth = 110 };
        add.Click += async (_, _) => await AddDirectoryAsync();
        var remove = new Button { Content = "Удалить", MinWidth = 100 };
        remove.Click += (_, _) => RemoveSelected();
        var go = new Button { Content = "Перейти", MinWidth = 100, IsDefault = true };
        go.Click += (_, _) => Confirm();
        var cancel = new Button { Content = "Отмена", MinWidth = 100, IsCancel = true };
        cancel.Click += (_, _) => { SelectedPath = null; Close(); };

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 8 };
        panel.Children.Add(new TextBlock { Text = "Быстрый доступ к часто используемым каталогам:" });
        panel.Children.Add(_list);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        buttons.Children.Add(add);
        buttons.Children.Add(remove);
        buttons.Children.Add(go);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>Перезаполняет список записями hotlist.</summary>
    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var entry in _service.Entries)
            _list.Items.Add(entry.Name ?? entry.Path);
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    /// <summary>Запрашивает путь и добавляет каталог в hotlist.</summary>
    private async Task AddDirectoryAsync()
    {
        var path = await UiHelpers.AskTextRelativeTo(this, "Добавить в hotlist", "Путь каталога:");
        if (string.IsNullOrWhiteSpace(path)) return;
        if (!Directory.Exists(path))
        {
            await UiHelpers.ConfirmRelativeTo(this, "Hotlist", $"Каталог не найден: {path}");
            return;
        }
        _service.Add(path);
        RefreshList();
    }

    /// <summary>Удаляет выбранную запись.</summary>
    private void RemoveSelected()
    {
        if (_list.SelectedIndex < 0 || _list.SelectedIndex >= _service.Entries.Count) return;
        _service.Remove(_service.Entries[_list.SelectedIndex].Path);
        RefreshList();
    }

    /// <summary>Закрывает диалог с выбранным каталогом.</summary>
    private void Confirm()
    {
        if (_list.SelectedIndex >= 0 && _list.SelectedIndex < _service.Entries.Count)
            SelectedPath = _service.Entries[_list.SelectedIndex].Path;
        Close();
    }
}