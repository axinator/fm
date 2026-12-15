using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог сравнения двух файлов (DIFF-01, аналог mcdiff):
/// вкладка «Текст» — построчное сравнение с подсветкой добавленных (зелёные),
/// удалённых (красные) и совпадающих строк, кнопки навигации по различиям;
/// вкладка «Бинарный» — потоковое сравнение с позицией первого расхождения.
/// Левый и правый файлы могут находиться на РАЗНЫХ файловых системах.
/// </summary>
public sealed class DiffDialog : Window
{
    private static readonly IBrush AddedBrush = Brushes.SeaGreen;
    private static readonly IBrush RemovedBrush = Brushes.Firebrick;
    private static readonly IBrush SameBrush = Brushes.Gray;

    private readonly ListBox _textList = new() { MinWidth = 720, MinHeight = 420 };
    private readonly List<int> _diffIndexes = [];
    private int _currentDiff = -1;

    /// <summary>Создаёт диалог сравнения файлов (общая ФС для обеих сторон — устаревший вариант).</summary>
    public DiffDialog(IFileSystem fs, string leftPath, string rightPath)
        : this(fs, leftPath, fs, rightPath)
    {
    }

    /// <summary>Создаёт диалог сравнения файлов на разных файловых системах (DIFF-01).</summary>
    public DiffDialog(IFileSystem leftFs, string leftPath, IFileSystem rightFs, string rightPath)
    {
        Title = "Сравнение файлов";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Margin = new Thickness(12, 12, 12, 4),
        };
        header.Children.Add(new TextBlock { Text = Path.GetFileName(leftPath), FontWeight = FontWeight.Bold });
        header.Children.Add(new TextBlock { Text = "→", VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(new TextBlock { Text = Path.GetFileName(rightPath), FontWeight = FontWeight.Bold });

        // Вкладки: текст и бинарный режим (DIFF-01/DIFF-02)
        var tabs = new TabControl { MinWidth = 740, MinHeight = 460 };
        tabs.Items.Add(BuildTextTab(leftFs, leftPath, rightFs, rightPath));
        tabs.Items.Add(BuildBinaryTab(leftFs, leftPath, rightFs, rightPath));

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 4 };
        panel.Children.Add(header);
        panel.Children.Add(tabs);
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        buttons.Children.Add(new Button { Content = "Закрыть", MinWidth = 100, IsCancel = true, IsDefault = true });
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>Вкладка «Текст»: построчное сравнение + навигация по различиям.</summary>
    private TabItem BuildTextTab(IFileSystem leftFs, string leftPath, IFileSystem rightFs, string rightPath)
    {
        IReadOnlyList<DiffLine> lines;
        try
        {
            lines = FileDiff.DiffFiles(leftFs, leftPath, rightFs, rightPath);
        }
        catch (Exception ex)
        {
            lines = [new DiffLine(DiffLineKind.Same, $"Ошибка чтения: {ex.Message}", 0, 0)];
        }

        // Индексы различающихся строк — для навигации «Предыдущее/Следующее различие»
        for (int i = 0; i < lines.Count; i++)
            if (lines[i].Kind != DiffLineKind.Same)
                _diffIndexes.Add(i);

        foreach (var line in lines)
            _textList.Items.Add(Render(line));

        var added = lines.Count(l => l.Kind == DiffLineKind.Added);
        var removed = lines.Count(l => l.Kind == DiffLineKind.Removed);
        var status = new TextBlock
        {
            Text = $"Строк: {lines.Count}; различий: {_diffIndexes.Count} (добавлено: {added}; удалено: {removed})",
            Margin = new Thickness(0, 8, 0, 0),
        };

        var navPrev = new Button { Content = "← Предыдущее различие", MinWidth = 170 };
        var navNext = new Button { Content = "Следующее различие →", MinWidth = 170 };
        navPrev.Click += (_, _) => MoveDiff(-1);
        navNext.Click += (_, _) => MoveDiff(+1);

        var nav = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 4, 0, 0),
        };
        nav.Children.Add(navPrev);
        nav.Children.Add(navNext);

        var tabContent = new StackPanel { Spacing = 4 };
        tabContent.Children.Add(nav);
        tabContent.Children.Add(_textList);
        tabContent.Children.Add(status);

        var tab = new TabItem { Header = "Текст", Content = tabContent };
        // Горячая клавиша: PgUp/PgDstn внутри списка переключает различия
        _textList.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down || e.Key == Key.PageDown) { MoveDiff(+1); e.Handled = true; }
            else if (e.Key == Key.Up || e.Key == Key.PageUp) { MoveDiff(-1); e.Handled = true; }
        };
        return tab;
    }

    /// <summary>Переход к предыдущему/следующему различию в списке текста.</summary>
    private void MoveDiff(int direction)
    {
        if (_diffIndexes.Count == 0) return;
        _currentDiff = (_currentDiff + direction + _diffIndexes.Count) % _diffIndexes.Count;
        _textList.SelectedIndex = _diffIndexes[_currentDiff];
    }

    /// <summary>Вкладка «Бинарный» (DIFF-02): потоковое сравнение и первое расхождение.</summary>
    private TabItem BuildBinaryTab(IFileSystem leftFs, string leftPath, IFileSystem rightFs, string rightPath)
    {
        var status = new TextBlock { Margin = new Thickness(0, 8, 0, 0) };
        var details = new TextBlock { FontFamily = new FontFamily("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace") };

        var compare = new Button { Content = "Сравнить побайтово", MinWidth = 170, HorizontalAlignment = HorizontalAlignment.Left };
        compare.Click += (_, _) =>
        {
            try
            {
                var result = FileDiff.DiffFilesBinary(leftFs, leftPath, rightFs, rightPath);
                if (result.Identical)
                {
                    status.Text = result.Truncated
                        ? "Файлы совпадают в пределах лимита сравнения (64 МБ)."
                        : "Файлы идентичны.";
                    details.Text = string.Empty;
                }
                else
                {
                    status.Text = $"Расхождение на позиции {result.Offset} (0-based).";
                    details.Text = $"Слева:  0x{result.LeftByte:X2} ({result.LeftByte})\n" +
                                   $"Справа: 0x{result.RightByte:X2} ({result.RightByte})";
                }
            }
            catch (Exception ex)
            {
                status.Text = $"Ошибка сравнения: {ex.Message}";
                details.Text = string.Empty;
            }
        };

        var tabContent = new StackPanel { Spacing = 8, Margin = new Thickness(4) };
        tabContent.Children.Add(new TextBlock
        {
            Text = "Потоковое сравнение без загрузки файлов в память (лимит: 64 МБ). " +
                   "При разной длине файлов расхождение показывается в позиции конца короткого файла.",
            TextWrapping = TextWrapping.Wrap,
        });
        tabContent.Children.Add(compare);
        tabContent.Children.Add(status);
        tabContent.Children.Add(details);
        return new TabItem { Header = "Бинарный", Content = tabContent };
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