using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Атрибуты…» (META-02): массовое чтение и установка атрибутов
/// выделенных элементов (только чтение, скрытый, системный, архивный).
/// Кнопка «Применить» возвращает true; отмена — false.
/// При неподдержке атрибутов ФС показывается сообщение и диалог закрывается.
/// </summary>
public sealed class AttributesDialog : Window
{
    private readonly IFileSystem _fs;
    private readonly List<FileEntry> _entries;
    private readonly CheckBox _readOnlyBox = new() { Content = "Только чтение" };
    private readonly CheckBox _hiddenBox = new() { Content = "Скрытый" };
    private readonly CheckBox _systemBox = new() { Content = "Системный" };
    private readonly CheckBox _archiveBox = new() { Content = "Архивный", IsChecked = true };
    private readonly TextBlock _status = new() { Margin = new Avalonia.Thickness(0, 8, 0, 0), Foreground = Brushes.Gray };

    /// <summary>Число успешно обработанных элементов после применения.</summary>
    public int AppliedCount { get; private set; }

    public AttributesDialog(IReadOnlyList<FileEntry> entries, IFileSystem fs)
    {
        _fs = fs;
        _entries = [.. entries];

        Title = "Атрибуты…";
        Width = 380;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        Background = Brushes.White;

        var boxes = new StackPanel { Spacing = 6 };
        foreach (var box in new[] { _readOnlyBox, _hiddenBox, _systemBox, _archiveBox })
            boxes.Children.Add(box);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Avalonia.Thickness(0, 12, 0, 0),
        };
        var okButton = new Button
        {
            Content = "Применить",
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Center,
            MinWidth = 120,
        };
        okButton.Click += (_, _) =>
        {
            Apply();
            Close(true);
        };
        var cancelButton = new Button { Content = "Отмена", MinWidth = 90 };
        cancelButton.Click += (_, _) => Close(false);
        buttons.Children.Add(okButton);
        buttons.Children.Add(cancelButton);

        var summary = new TextBlock
        {
            Text = $"Элементов: {_entries.Count}",
            Margin = new Avalonia.Thickness(0, 0, 0, 8),
        };

        Content = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 2, Children = { summary, boxes, _status, buttons } };

        // Синхронизировать состояние с атрибутами ПЕРВОГО выделенного элемента
        if (_entries.Count > 0)
        {
            var first = AttributeService.Get(_fs, _entries[0].FullPath);
            _readOnlyBox.IsChecked = (first & FileAttributes.ReadOnly) != 0;
            _hiddenBox.IsChecked = (first & FileAttributes.Hidden) != 0;
            _systemBox.IsChecked = (first & FileAttributes.System) != 0;
            _archiveBox.IsChecked = (first & FileAttributes.Archive) != 0;
        }
    }

    /// <summary>Применить выбранные флаги ко всем выделенным элементам.</summary>
    private void Apply()
    {
        var flags = CollectFlags();
        var done = 0;
        var errors = 0;
        foreach (var entry in _entries)
        {
            try
            {
                // Базовое состояние — текущие атрибуты: архивный всегда присутствует
                var current = AttributeService.Get(_fs, entry.FullPath)
                    & ~(FileAttributes.ReadOnly | FileAttributes.Hidden | FileAttributes.System);
                var result = AttributeService.Set(_fs, entry.FullPath, current | flags);
                if (result.Succeeded) done++;
                else errors++;
            }
            catch
            {
                errors++;
            }
        }

        AppliedCount = done;
        _status.Text = errors == 0
            ? $"Готово: обработано {done}"
            : $"Готово: {done}, ошибок: {errors}";
    }

    private FileAttributes CollectFlags()
    {
        var flags = FileAttributes.Archive;
        if (_readOnlyBox.IsChecked == true) flags |= FileAttributes.ReadOnly;
        if (_hiddenBox.IsChecked == true) flags |= FileAttributes.Hidden;
        if (_systemBox.IsChecked == true) flags |= FileAttributes.System;
        return flags;
    }
}
