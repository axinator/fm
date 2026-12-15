using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Вспомогательные диалоги FiFM: ввод текста, подтверждение «Да/Нет», выбор действия,
/// свойства элемента (Alt+Enter). Кнопка OK закрывает окно результатом true,
/// «Отмена»/Esc — false.
/// </summary>
public static class UiHelpers
{
    /// <summary>Шрифт с моноширинным начертанием для просмотра/свойств.</summary>
    /// <summary>Моноширинный шрифт для путей/дампв (общий для диалогов).</summary>
    internal static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");

    /// <summary>
    /// Запрашивает у пользователя текст. Возвращает строку или null при отмене.
    /// </summary>
    public static async Task<string?> AskText(string title, string prompt, string initial = "")
    {
        var (dialog, input) = CreateShell(title);
        var ok = OkButton(dialog, result: true);
        var cancel = CancelButton(dialog);

        dialog.Content = Body(
            new TextBlock { Text = prompt },
            input,
            Buttons(ok, cancel));

        var accepted = await ShowModal<bool>(dialog);
        return accepted == true ? input.Text : null;
    }

    /// <summary>Запрашивает подтверждение «Да/Нет».</summary>
    public static async Task<bool> Confirm(string title, string message)
    {
        var (dialog, _) = CreateShell(title);
        dialog.Content = Body(
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            Buttons(OkButton(dialog, result: true, content: "Да"), CancelButton(dialog)));

        return await ShowModal<bool>(dialog) == true;
    }

    /// <summary>Спрашивает, перезаписывать ли существующие файлы в целевом каталоге.</summary>
    public static async Task<bool> ConfirmOverwrite(string destDir)
        => await Confirm("Копирование/перемещение",
            $"Целевой каталог: {destDir}\nПерезаписывать существующие файлы?");

    /// <summary>
    /// Запрашивает действие при перетаскивании без модификаторов (стиль TC):
    /// «Копировать» / «Переместить» / отмена (null).
    /// </summary>
    public static async Task<DropAction?> ChooseCopyOrMove()
    {
        var (dialog, _) = CreateShell("Перетаскивание элементов");
        var copy = new Button { Content = "Копировать", MinWidth = 100, IsDefault = true };
        var move = new Button { Content = "Переместить", MinWidth = 100 };
        var cancel = new Button { Content = "Отмена", MinWidth = 100, IsCancel = true };
        copy.Click += (_, _) => dialog.Close(DropAction.Copy);
        move.Click += (_, _) => dialog.Close(DropAction.Move);
        dialog.Content = Body(
            new TextBlock { Text = "Что сделать с перетаскиваемыми элементами?", TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            Buttons(copy, move, cancel));
        var result = await ShowModal<DropAction>(dialog);
        return result is DropAction da ? da : null;
    }

    /// <summary>
    /// Диалог выбора из нескольких вариантов; возвращает индекс выбранного
    /// варианта или -1 при отмене/закрытии.
    /// </summary>
    public static async Task<int> AskChoice(string title, string prompt, params string[] options)
    {
        var (dialog, _) = CreateShell(title);
        var buttons = new List<Button>();
        for (int i = 0; i < options.Length; i++)
        {
            var index = i;
            var button = new Button { Content = options[i], MinWidth = 120, IsDefault = i == 0 };
            button.Click += (_, _) => dialog.Close(index);
            buttons.Add(button);
        }
        var cancel = new Button { Content = "Отмена", MinWidth = 120, IsCancel = true };
        cancel.Click += (_, _) => dialog.Close(-1);
        buttons.Add(cancel);
        dialog.Content = Body(
            new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            Buttons(buttons.ToArray()));
        var result = await ShowModal<int>(dialog);
        return result;
    }

    /// <summary>
    /// <summary>Копирует текст в системный буфер обмена (OPS-11).</summary>
    public static async Task SetClipboardText(string text)
    {
        var owner = Owner();
        if (owner is null) return;
        var topLevel = Avalonia.Controls.TopLevel.GetTopLevel(owner);
        if (topLevel?.Clipboard is { } clipboard)
            await clipboard.SetTextAsync(text);
    }

    /// <summary>Сводка по выделению элементов (META-04): количество файлов и
    /// каталогов, суммарный размер, скрытые, самый большой файл,
    /// разбивка по расширениям (топ-10 по убыванию размера).
    /// </summary>
    public static void ShowSelectionSummary(IReadOnlyList<FileEntry> selected, IFileSystem fs, string title)
    {
        var summary = SelectionSummary.Calculate(fs, selected);
        var lines = new List<string>
        {
            "СВОДКА ПО ВЫДЕЛЕНИЮ",
            new string('-', 40),
            $"Элементов: {summary.TotalEntries} (файлов: {summary.Files}, каталогов: {summary.Directories})",
            $"Суммарный размер: {FileEntry.FormatSize(summary.TotalBytes)} ({summary.TotalBytes} байт)",
            $"Скрытых элементов: {summary.HiddenCount}",
        };
        if (summary.Largest is { } largest)
            lines.Add($"Самый большой файл: {largest.FullPath} ({FileEntry.FormatSize(largest.Size)})");

        if (summary.Extensions.Count > 0)
        {
            lines.Add(string.Empty);
            lines.Add("По расширениям (убывание размера):");
            foreach (var stat in summary.Extensions.Take(10))
                lines.Add($"  {stat.Extension,-12} {stat.Count,6} шт.  {FileEntry.FormatSize(stat.TotalBytes),12}");
            if (summary.Extensions.Count > 10)
                lines.Add($"  … и ещё {summary.Extensions.Count - 10} расширений");
        }

        var dialog = CreateViewerShell($"Свойства выделенного — {title}");
        dialog.Content = Body(new TextBlock
        {
            Text = string.Join("\n", lines),
            FontFamily = MonoFont,
            MaxWidth = 620,
        });
        _ = ShowModal<object>(dialog);
    }

    /// <summary>
    /// Диалог свойств элемента (Alt+Enter): имя, путь, тип, размер
    /// (для каталога — рекурсивный подсчёт), дата изменения, атрибуты.
    /// </summary>
    public static void ShowProperties(FileEntry entry)
    {
        var lines = new List<string>
        {
            $"Имя: {entry.Name}",
            $"Путь: {entry.FullPath}",
            $"Тип: {(entry.IsDirectory ? "Каталог" : "Файл")}",
        };

        if (entry.IsDirectory)
        {
            var (size, count) = CalculateDirectorySize(entry.FullPath);
            lines.Add($"Размер: {FileEntry.FormatSize(size)} (элементов: {count})");
        }
        else
        {
            lines.Add($"Размер: {FileEntry.FormatSize(entry.Size)} ({entry.Size} байт)");
        }

        if (entry.Modified != default)
            lines.Add($"Изменён: {entry.Modified:dd.MM.yyyy HH:mm:ss}");
        lines.Add($"Атрибуты: {entry.Attributes}");
        lines.Add($"Свободно: {FileEntry.FormatSize(new DriveInfo(Path.GetPathRoot(entry.FullPath)!).AvailableFreeSpace)}");

        var dialog = CreateViewerShell($"Свойства — {entry.Name}");
        dialog.Content = Body(new TextBlock
        {
            Text = string.Join("\n", lines),
            FontFamily = MonoFont,
            MaxWidth = 560,
        });
        _ = ShowModal<object>(dialog);
    }

    /// <summary>Рекурсивно считает размер и число элементов каталога.</summary>
    private static (long Size, int Count) CalculateDirectorySize(string path)
    {
        long size = 0;
        var count = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
            {
                size += new FileInfo(file).Length;
                count++;
            }
        }
        catch (Exception)
        {
            // Недоступные вложенные каталоги пропускаем
        }
        return (size, count);
    }

    /// <summary>Создаёт модальное окно с настройками по умолчанию и полем ввода.</summary>
    private static (Window Dialog, TextBox Input) CreateShell(string title)
    {
        var dialog = new Window
        {
            Title = title,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            CanResize = false,
        };
        return (dialog, new TextBox { MinWidth = 320 });
    }

    /// <summary>Создаёт окно просмотрщика/свойств заданного размера.</summary>
    private static Window CreateViewerShell(string title) => new()
    {
        Title = title,
        Width = 780,
        Height = 560,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
    };

    /// <summary>Кнопка OK: закрывает диалог значением <paramref name="result"/>.</summary>
    private static Button OkButton(Window dialog, bool result, string content = "OK")
    {
        var button = new Button { Content = content, MinWidth = 80, IsDefault = true };
        button.Click += (_, _) => dialog.Close(result);
        return button;
    }

    /// <summary>Кнопка «Отмена» (закрывает диалог false).</summary>
    private static Button CancelButton(Window dialog)
    {
        var button = new Button { Content = "Отмена", MinWidth = 80, IsCancel = true };
        button.Click += (_, _) => dialog.Close(false);
        return button;
    }

    /// <summary>Строка из кнопок, выровненная вправо.</summary>
    private static Control Buttons(params Button[] buttons)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        foreach (var b in buttons) panel.Children.Add(b);
        return panel;
    }

    /// <summary>Тело диалога: элементы содержимого + кнопки, с отступами.</summary>
    private static Control Body(params Control[] content)
    {
        var panel = new StackPanel { Spacing = 12, Margin = new Thickness(16) };
        foreach (var c in content) panel.Children.Add(c);
        return panel;
    }

    /// <summary>Главное окно приложения или null (для Owner у диалогов).</summary>
    private static Window? Owner() => (Application.Current?.ApplicationLifetime
        as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    /// <summary>Показывает диалог модально относительно главного окна.</summary>
    private static async Task<T?> ShowModal<T>(Window dialog)
    {
        var owner = Owner();
        // Диалоги всегда вызываются из главного окна; если его нет — отмена.
        if (owner is null) return default;
        return await dialog.ShowDialog<T>(owner);
    }

    /// <summary>Текстовый ввод относительно указанного окна (вложенные диалоги).</summary>
    public static async Task<string?> AskTextRelativeTo(Window owner, string title, string prompt, string initial = "")
    {
        var (dialog, input) = CreateShell(title);
        input.Text = initial;
        var ok = OkButton(dialog, result: true);
        var cancel = CancelButton(dialog);
        dialog.Content = Body(
            new TextBlock { Text = prompt },
            input,
            Buttons(ok, cancel));
        var accepted = await dialog.ShowDialog<bool>(owner);
        return accepted ? input.Text : null;
    }

    /// <summary>Подтверждение относительно указанного окна (вложенные диалоги).</summary>
    public static async Task<bool> ConfirmRelativeTo(Window owner, string title, string message)
    {
        var (dialog, _) = CreateShell(title);
        var ok = OkButton(dialog, true);
        var cancel = CancelButton(dialog);
        dialog.Content = Body(
            new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
            Buttons(ok, cancel));
        return await dialog.ShowDialog<bool>(owner);
    }
}
