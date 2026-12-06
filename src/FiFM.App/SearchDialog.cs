using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог поиска файлов (Alt+F7) в стиле TC: маска, базовый каталог,
/// подкаталоги, скрытые файлы, минимальный размер. Найденные элементы
/// можно открыть (Enter/двойной клик) или скопировать в активную панель.
/// </summary>
public sealed class SearchDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly FileOperations _ops;
    private readonly SearchService _search;
    private readonly LauncherService _launcher = new(new SystemProcessStarter());

    private readonly TextBox _mask = new() { Text = "*", MinWidth = 200 };
    private readonly TextBox _root;
    private readonly CheckBox _subdirs = new() { Content = "Искать в подкаталогах", IsChecked = true };
    private readonly CheckBox _hidden = new() { Content = "Включая скрытые" };
    private readonly TextBox _minSize = new() { Text = "0", MinWidth = 80 };
    private readonly TextBlock _status = new();

    private readonly ObservableCollection<HitView> _display = new();
    private readonly List<SearchHit> _hits = new();
    private readonly ListBox _results = new();

    /// <summary>Обёртка результата для отображения в списке (список = 1:1 к _hits).</summary>
    private sealed class HitView
    {
        public SearchHit Hit { get; init; } = null!;

        /// <summary>Строка отображения: имя, размер, каталог.</summary>
        public override string ToString() =>
            $"{Hit.Entry.Name,-30} {FileEntry.FormatSize(Hit.Entry.Size),12}  {Hit.Directory}";
    }

    public SearchDialog(MainViewModel vm, FileOperations ops)
    {
        _vm = vm;
        _ops = ops;
        _search = new SearchService(vm.FileSystem);
        _root = new TextBox { Text = vm.Active.CurrentPath, MinWidth = 320 };

        Title = "Поиск файлов (Alt+F7)";
        Width = 640;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _results.DoubleTapped += (_, _) => OpenSelected();
        _results.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { OpenSelected(); e.Handled = true; }
        };
        _results.ItemsSource = _display;

        var form = Form();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var start = Button("Найти", OnSearch);
        var copyToPanel = Button("Копировать в панель", CopyToActive);
        var close = Button("Закрыть", () => Close());
        buttons.Children.Add(start);
        buttons.Children.Add(copyToPanel);
        buttons.Children.Add(close);

        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        panel.Children.Add(form);
        panel.Children.Add(_results);
        panel.Children.Add(_status);
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>Собирает форму параметров поиска.</summary>
    private Control Form()
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,80") };

        var labels = new[]
        {
            (Control)new TextBlock { Text = "Маска:" },
            (Control)new TextBlock { Text = "Базовый каталог:" },
            (Control)new TextBlock { Text = "Мин. размер (байт):" },
        };
        var controls = new Control[] { _mask, _root, _minSize };
        for (var i = 0; i < labels.Length; i++)
        {
            Grid.SetRow(labels[i], i);
            Grid.SetColumn(labels[i], 0);
            labels[i].Margin = new Thickness(0, 4, 8, 0);
            controls[i].Margin = new Thickness(0, 0, 0, 4);
        }
        ((Control)_mask).Margin = new Thickness(0, 0, 12, 4);
        Grid.SetRow(_subdirs, 3); Grid.SetColumn(_subdirs, 0); Grid.SetColumnSpan(_subdirs, 4);
        Grid.SetRow(_hidden, 4); Grid.SetColumn(_hidden, 0); Grid.SetColumnSpan(_hidden, 4);
        grid.Children.Add(labels[0]);
        grid.Children.Add(labels[1]);
        grid.Children.Add(labels[2]);
        grid.Children.Add(controls[0]);
        grid.Children.Add(controls[1]);
        grid.Children.Add(controls[2]);
        grid.Children.Add(_subdirs);
        grid.Children.Add(_hidden);
        return grid;
    }

    /// <summary>Создаёт кнопку с обработчиком.</summary>
    private static Button Button(string text, Action action)
    {
        var b = new Button { Content = text, MinWidth = 110 };
        b.Click += (_, _) => action();
        return b;
    }

    /// <summary>Запускает поиск и отображает результаты.</summary>
    private void OnSearch()
    {
        _hits.Clear();
        _display.Clear();
        if (!long.TryParse(_minSize.Text, out var minSize) || minSize < 0) minSize = 0;

        var options = new SearchOptions
        {
            Mask = string.IsNullOrWhiteSpace(_mask.Text) ? "*" : _mask.Text.Trim(),
            Subdirectories = _subdirs.IsChecked == true,
            ShowHidden = _hidden.IsChecked == true,
            MinSize = minSize,
        };

        var result = _search.Search((_root.Text ?? "").Trim(), options);
        _hits.AddRange(result.Hits);
        foreach (var hit in result.Hits)
            _display.Add(new HitView { Hit = hit });

        _status.Text = result.Errors.Count == 0
            ? $"Найдено: {result.Hits.Count}"
            : $"Найдено: {result.Hits.Count}; пропущено ошибок доступа: {result.Errors.Count}";
    }

    /// <summary>Открывает выбранный результат: каталог — навигация, файл — запуск.</summary>
    private void OpenSelected()
    {
        var index = _results.SelectedIndex;
        if (index < 0 || index >= _hits.Count) return;
        var hit = _hits[index];
        if (hit.Entry.IsDirectory)
        {
            try
            {
                _vm.Active.Model.NavigateTo(hit.Directory);
                _vm.UpdateAll();
            }
            catch (DirectoryNotFoundException)
            {
                _status.Text = "Каталог недоступен.";
            }
        }
        else
        {
            _launcher.OpenFile(hit.FullPath);
        }
    }

    /// <summary>Копирует выбранные найденные элементы в активный каталог.</summary>
    private void CopyToActive()
    {
        var entries = (_results.SelectedItems is { } sel
                ? sel.OfType<HitView>()
                : Enumerable.Empty<HitView>())
            .Select(v => v.Hit.Entry)
            .ToList();
        if (entries.Count == 0) return;

        var result = _ops.Copy(entries, _vm.Active.CurrentPath, false, null);
        _status.Text = result.Succeeded
            ? $"Скопировано: {result.ProcessedCount}"
            : $"Ошибок: {result.Errors.Count}";
        _vm.UpdateAll();
    }
}
