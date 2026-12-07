using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог построчного сравнения двух файлов (аналог mcdiff):
/// показывает добавленные (зелёные), удалённые (красные) и совпадающие строки.
/// </summary>
public sealed class DiffDialog : Window
{
    private static readonly IBrush AddedBrush = Brushes.SeaGreen;
    private static readonly IBrush RemovedBrush = Brushes.Firebrick;
    private static readonly IBrush SameBrush = Brushes.Gray;

    /// <summary>Создаёт диалог сравнения файлов.</summary>
    public DiffDialog(IFileSystem fs, string leftPath, string rightPath)
    {
        Title = "Сравнение файлов";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var list = new ListBox { MinWidth = 720, MinHeight = 420 };

        IReadOnlyList<DiffLine> lines;
        try
        {
            lines = FileDiff.DiffFiles(fs, leftPath, rightPath);
        }
        catch (Exception ex)
        {
            lines = [new DiffLine(DiffLineKind.Same, $"Ошибка чтения: {ex.Message}", 0, 0)];
        }

        foreach (var line in lines)
            list.Items.Add(Render(line));

        var added = lines.Count(l => l.Kind == DiffLineKind.Added);
        var removed = lines.Count(l => l.Kind == DiffLineKind.Removed);
        var status = new TextBlock
        {
            Text = $"Строк: {lines.Count}; добавлено: {added}; удалено: {removed}",
            Margin = new Thickness(0, 8, 0, 0),
        };

        var close = new Button { Content = "Закрыть", MinWidth = 100, IsCancel = true, IsDefault = true };

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(12, 12, 12, 4),
        };
        header.Children.Add(new TextBlock { Text = Path.GetFileName(leftPath), FontWeight = FontWeight.Bold });
        header.Children.Add(new TextBlock { Text = "→", VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock { Text = Path.GetFileName(rightPath), FontWeight = FontWeight.Bold });

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 4 };
        panel.Children.Add(header);
        panel.Children.Add(list);
        panel.Children.Add(status);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        buttons.Children.Add(close);
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>Оформляет одну строку diff с цветом по типу.</summary>
    private static TextBlock Render(DiffLine line)
    {
        var (prefix, brush) = line.Kind switch
        {
            DiffLineKind.Added => ("+", AddedBrush),
            DiffLineKind.Removed => ("−", RemovedBrush),
            _ => (" ", SameBrush),
        };
        var number = line.Kind switch
        {
            DiffLineKind.Same => line.LeftNumber.ToString(),
            DiffLineKind.Added => line.RightNumber.ToString(),
            _ => line.LeftNumber.ToString(),
        };
        return new TextBlock
        {
            Text = $"{number,4} {prefix} {line.Text}",
            Foreground = brush,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace"),
        };
    }
}