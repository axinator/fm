using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Внутренний редактор (аналог TC F4 / mcedit): открывает файл для правки,
/// Ctrl+S — сохранение. Бинарные файлы открываются только для чтения.
/// </summary>
public sealed class EditorDialog : Window
{
    private static readonly FontFamily MonoFont =
        new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");

    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly TextBox _box;
    private readonly TextBlock _status;
    private readonly Encoding _encoding;
    private readonly bool _hasBom;
    private readonly bool _binary;

    /// <summary>Создаёт редактор файла.</summary>
    public EditorDialog(IFileSystem fs, string path)
    {
        _fs = fs;
        _path = path;

        Title = $"Редактирование — {Path.GetFileName(path)}";
        Width = 900;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        TextPreview preview;
        try
        {
            preview = ChunkedTextReader.Read(_fs, path);
        }
        catch (Exception ex)
        {
            preview = new TextPreview(
                $"Не удалось прочитать файл: {ex.Message}", Encoding.UTF8, false, false, false);
        }

        _encoding = preview.Encoding;
        _hasBom = preview.HasBom;
        _binary = preview.IsBinary;

        _box = new TextBox
        {
            Text = preview.Text,
            AcceptsReturn = true,
            FontFamily = MonoFont,
            IsReadOnly = _binary,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_box, ScrollBarVisibility.Auto);

        _status = new TextBlock
        {
            Text = _binary
                ? "Бинарный файл — только чтение"
                : $"Кодировка: {_encoding.WebName}{(_hasBom ? " (BOM)" : "")}",
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Brushes.Gray,
        };

        var save = new Button { Content = "Сохранить (Ctrl+S)", MinWidth = 140 };
        save.Click += (_, _) => Save();
        var close = new Button { Content = "Закрыть", MinWidth = 90, IsCancel = true };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
        };
        buttons.Children.Add(save);
        buttons.Children.Add(close);

        var bottomBar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        bottomBar.Children.Add(buttons);
        bottomBar.Children.Add(_status);
        DockPanel.SetDock(bottomBar, Dock.Bottom);

        var root = new DockPanel { Margin = new Thickness(12) };
        root.Children.Add(bottomBar);
        root.Children.Add(_box);
        Content = root;

        KeyDown += OnKeyDown;
    }

    /// <summary>Ctrl+S — сохранить файл.</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Save();
            e.Handled = true;
        }
    }

    /// <summary>Сохраняет текст с исходной кодировкой и BOM (если он был).</summary>
    private void Save()
    {
        if (_binary)
        {
            _status.Text = "Бинарный файл нельзя сохранить";
            _status.Foreground = Brushes.Firebrick;
            return;
        }

        try
        {
            var text = _box.Text ?? string.Empty;
            var body = _encoding.GetBytes(text);
            byte[] bytes;
            if (_hasBom)
            {
                var preamble = _encoding.GetPreamble();
                bytes = new byte[preamble.Length + body.Length];
                preamble.CopyTo(bytes, 0);
                body.CopyTo(bytes, preamble.Length);
            }
            else
            {
                bytes = body;
            }

            _fs.WriteAllBytes(_path, bytes);
            _status.Text = $"Сохранено ({text.Length} символов)";
            _status.Foreground = Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            _status.Text = $"Ошибка сохранения: {ex.Message}";
            _status.Foreground = Brushes.Firebrick;
        }
    }
}