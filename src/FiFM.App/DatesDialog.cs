using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Дата и время…» (META-01, этап 25, аналог «Изменить дату» в
/// Total Commander): чтение и установка дат создания/доступа/записи
/// выделенных элементов активной панели.
/// Режимы: один элемент (поля предзаполняются текущими датами) или
/// несколько (пакетный режим — меняются только отмеченные даты).
/// Для ФС без поддержки дат (флаг FileTimes) выводит сообщение
/// об ограничении — без вызова NotSupportedException.
/// </summary>
public sealed class DatesDialog : Window
{
    // Формат ввода дат, совпадающий с форматом колонки «Изменён»
    private const string InputFormat = "dd.MM.yyyy HH:mm";

    private static readonly CultureInfo RuCulture = CultureInfo.GetCultureInfo("ru-RU");

    private readonly IReadOnlyList<FileEntry> _entries;
    private readonly IFileSystem _fs;
    private readonly FileTimesService _service = new();

    // Строки дат: [индекс 0=создание, 1=доступ, 2=запись]
    private readonly CheckBox[] _apply = new CheckBox[3];
    private readonly TextBox[] _input = new TextBox[3];
    private readonly TextBlock _status = new();

    /// <summary>Создаёт диалог дат для списка элементов на указанной ФС.</summary>
    public DatesDialog(IReadOnlyList<FileEntry> entries, IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(fs);
        _entries = entries;
        _fs = fs;

        Title = entries.Count == 1 ? $"Дата — {entries[0].Name}" : $"Дата — {entries.Count} элементов";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 460;

        // Деградация по capabilities: ФС без поддержки дат
        if (!FileTimesService.Supports(fs))
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "Эта файловая система не поддерживает изменение дат." },
                    new TextBlock { Text = "Доступно на локальной ФС и FTP-подключении." },
                    MakeButton("Закрыть", true),
                },
            };
            return;
        }

        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*");
        grid.RowDefinitions = new RowDefinitions("Auto,Auto,Auto");

        string[] labels = ["Создание:", "Доступ:", "Запись:"];
        for (int i = 0; i < 3; i++)
        {
            var label = new TextBlock { Text = labels[i], VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, i);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            // Чекбокс «менять ли эту дату» (по умолчанию выключен)
            var check = new CheckBox();
            Grid.SetRow(check, i);
            Grid.SetColumn(check, 1);
            grid.Children.Add(check);
            _apply[i] = check;

            var box = new TextBox { MinWidth = 140, IsEnabled = false };
            Grid.SetRow(box, i);
            Grid.SetColumn(box, 2);
            grid.Children.Add(box);
            _input[i] = box;

            // TextBox активен только вместе с чекбоксом
            check.IsCheckedChanged += (_, _) => box.IsEnabled = check.IsChecked == true;
        }

        // Предзаполнение: один элемент — текущие даты; много — пустые поля
        if (entries.Count == 1)
            PrefillSingle(entries[0]);

        _status.Foreground = Avalonia.Media.Brushes.OrangeRed;
        _status.TextWrapping = Avalonia.Media.TextWrapping.Wrap;

        var ok = MakeButton("Применить", false);
        ok.IsDefault = true;
        ok.Click += (_, _) => Apply();
        var cancel = MakeButton("Отмена", false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                new TextBlock
                {
                    Text = entries.Count == 1
                        ? $"Путь: {entries[0].FullPath}"
                        : $"Элементов: {entries.Count}",
                    MaxWidth = 420,
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                },
                grid,
                new TextBlock
                {
                    Text = $"Формат: {InputFormat}; незаполненные даты не меняются.",
                    FontSize = 11,
                },
                _status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { ok, cancel },
                },
            },
        };
    }

    /// <summary>Заполняет поля текущими датами единственного элемента.</summary>
    private void PrefillSingle(FileEntry entry)
    {
        try
        {
            var times = _service.Get(_fs, entry.FullPath);
            SetIfValid(0, times.Created, times.HasCreation);
            SetIfValid(1, times.LastAccess, true);
            SetIfValid(2, times.LastWrite, true);
        }
        catch (Exception ex)
        {
            _status.Text = $"Не удалось прочитать даты: {ex.Message}";
        }
    }

    /// <summary>Ставит дату в поле ввода; MinValue (не поддерживается) — прочерк.</summary>
    private void SetIfValid(int index, DateTime value, bool supported)
    {
        if (!supported)
        {
            _input[index].Text = "—";
            _apply[index].IsEnabled = false;
            return;
        }
        _input[index].Text = value.ToLocalTime().ToString(InputFormat, RuCulture);
    }

    /// <summary>Читает и валидирует отмеченную дату; null — дата не помечена.</summary>
    private DateTime? ParseChecked(int index, string label)
    {
        if (_apply[index].IsChecked != true) return null;

        var text = _input[index].Text?.Trim();
        if (string.IsNullOrEmpty(text))
            throw new ArgumentException($"Не задана дата «{label}»", nameof(text));

        // Принимаем формат с секунд/долей секунды и формат без времени
        if (!DateTime.TryParseExact(text,
                ["dd.MM.yyyy HH:mm", "dd.MM.yyyy HH:mm:ss", InputFormat + "s"],
                RuCulture, DateTimeStyles.None, out var parsed))
            throw new ArgumentException($"Неверный формат даты «{label}»: {text}", nameof(text));

        if (!FileTimes.IsValidYear(parsed))
            throw new ArgumentException(
                $"Год даты «{label}» вне диапазона {FileTimes.MinYear}..{FileTimes.MaxYear}", nameof(text));

        return parsed;
    }

    /// <summary>Применяет отмеченные даты ко всем элементам и закрывает диалог.</summary>
    private void Apply()
    {
        try
        {
            var created = ParseChecked(0, "создание");
            var access = ParseChecked(1, "доступ");
            var write = ParseChecked(2, "запись");
            if (created is null && access is null && write is null)
            {
                _status.Text = "Отметьте хотя бы одну дату для изменения";
                return;
            }

            // Удалённые ФС хранят даты в UTC: переводим локальный ввод в UTC
            var paths = _entries.Select(e => e.FullPath).ToList();
            var result = _service.ApplyBatch(
                _fs, paths,
                ToUtc(created), ToUtc(access), ToUtc(write));

            if (result.AllOk)
            {
                Close();
            }
            else
            {
                _status.Text = $"Готово: {result.Succeeded} ок, {result.Failed} ошибок. " +
                    string.Join("; ", result.Errors.Take(3));
            }
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }

    /// <summary>Переводит локальную дату в UTC (для FTP и in-memory ФС).</summary>
    private static DateTime? ToUtc(DateTime? local) =>
        local is { } v ? v.ToUniversalTime() : null;

    /// <summary>Создаёт кнопку с единым отступом.</summary>
    private static Button MakeButton(string text, bool isDefault) => new()
    {
        Content = text,
        MinWidth = 100,
        IsDefault = isDefault,
    };
}
