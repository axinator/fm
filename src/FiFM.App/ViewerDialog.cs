using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Внутренний просмотрщик 2.0 (аналог TC F3 / mcview): вкладки «Текст», «Hex»
/// и «Картинка». Большие файлы читаются чанками, кодировка и бинарность
/// определяются автоматически.
/// </summary>
public sealed class ViewerDialog : Window
{
    private static readonly FontFamily MonoFont =
        new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");

    /// <summary>Поддерживаемые расширения изображений.</summary>
    private static readonly string[] ImageExtensions =
        [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp"];

    // Лимиты чтения
    private const int TextLimit = 1024 * 1024;   // текст: 1 МБ
    private const int HexLimit = 256 * 1024;     // hex: 256 КБ

    /// <summary>Создаёт просмотрщик файла.</summary>
    public ViewerDialog(string path)
    {
        Title = $"Просмотр — {Path.GetFileName(path)}";
        Width = 900;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Текст", Content = BuildTextTab(path) });
        tabs.Items.Add(new TabItem { Header = "Hex", Content = BuildHexTab(path) });
        tabs.Items.Add(new TabItem { Header = "Картинка", Content = BuildImageTab(path) });

        Content = tabs;
    }

    /// <summary>Вкладка «Текст»: декодированный текст в определённой кодировке.</summary>
    private static Control BuildTextTab(string path)
    {
        TextPreview preview;
        try
        {
            preview = ChunkedTextReader.Read(path, TextLimit);
        }
        catch (Exception ex)
        {
            return Message($"Не удалось прочитать файл: {ex.Message}");
        }

        var text = preview.Text;
        if (preview.IsBinary)
            text = "Файл похож на бинарный — смотрите вкладку «Hex».";
        if (preview.Truncated)
            text += "\n\n… файл обрезан (показаны первые байты)";

        return MakeReadOnlyBox(text);
    }

    /// <summary>Вкладка «Hex»: шестнадцатеричный дамп первых байтов.</summary>
    private static Control BuildHexTab(string path)
    {
        try
        {
            var bytes = ChunkedTextReader.ReadBytes(path, HexLimit);
            var lines = HexDump.Format(bytes, HexLimit);
            return MakeReadOnlyBox(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            return Message($"Не удалось прочитать файл: {ex.Message}");
        }
    }

    /// <summary>Вкладка «Картинка»: изображение, если формат поддерживается.</summary>
    private static Control BuildImageTab(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (!ImageExtensions.Contains(ext))
            return Message("Файл не является поддерживаемым изображением.");

        try
        {
            var bitmap = new Bitmap(path);
            return new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(8),
            };
        }
        catch (Exception ex)
        {
            return Message($"Не удалось загрузить изображение: {ex.Message}");
        }
    }

    /// <summary>Создаёт только-для-чтения поле с моноширинным шрифтом и скроллами.</summary>
    private static TextBox MakeReadOnlyBox(string text)
    {
        var box = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            AcceptsReturn = true,
            FontFamily = MonoFont,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        return box;
    }

    /// <summary>Сообщение об ошибке/отсутствии данных.</summary>
    private static TextBlock Message(string text) => new()
    {
        Text = text,
        Margin = new Thickness(16),
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };
}