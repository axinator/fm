using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Внутренний редактор (аналог TC F4 / mcedit): открывает файл для правки,
/// Ctrl+S — сохранение. Бинарные файлы открываются только для чтения.
/// EDIT-02: автосохранение по простою (2 с) и перезагрузка при внешнем
/// изменении файла (другая программа изменила его на диске).
/// </summary>
public sealed class EditorDialog : Window
{
    private static readonly FontFamily MonoFont =
        new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");

    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly TextBox _box;
    private readonly TextBox _searchBox;
    private readonly TextBlock _status;
    private readonly EditorSession? _session; // null — бинарный файл (только чтение)
    private readonly DispatcherTimer _timer;
    private Encoding _encoding;
    private bool _hasBom;
    private EolKind _eol; // VIEW-03: переводы строк исходного файла
    private readonly bool _binary;
    private bool _reloading; // защита от «грязнения» при программной перезагрузке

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
        _eol = EolDetector.Detect(preview.Text); // VIEW-03

        // EDIT-03: файл с атрибутом «только чтение» открываем без возможности записи
        var fileAttributes = _fs.GetFileInfo(_path);
        var readOnlyAttr = !_binary && fileAttributes?.IsReadOnly == true;

        _box = new TextBox
        {
            Text = preview.Text,
            AcceptsReturn = true,
            FontFamily = MonoFont,
            IsReadOnly = _binary || readOnlyAttr,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_box, ScrollBarVisibility.Auto);
        _box.TextChanged += (_, _) =>
        {
            // Любая правка делает текст «грязным» (EDIT-02)
            if (!_reloading && _session is not null)
                _session.MarkDirty(DateTime.Now);
        };

        // EDIT-01: поиск по тексту (Enter в поле поиска — следующее вхождение)
        _searchBox = new TextBox
        {
            Watermark = "Поиск… (Ctrl+F)",
            MinWidth = 220,
            IsVisible = false,
        };
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                FindNext();
                e.Handled = true;
            }
        };

        _status = new TextBlock
        {
            Text = _binary
                ? "Бинарный файл — только чтение"
                : readOnlyAttr
                    ? "Файл «только чтение» — снимите атрибут, чтобы редактировать"
                    : $"Кодировка: {_encoding.WebName}{(_hasBom ? " (BOM)" : "")}, EOL: {EolDetector.Describe(_eol)}",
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
        buttons.Children.Add(_searchBox);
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

        // EDIT-01: позиция курсора (строка/столбец) — по клику мышью и смене клавиш
        _box.PointerPressed += (_, _) => UpdateCaretStatus(_box.CaretIndex);
        _box.KeyUp += (_, _) => UpdateCaretStatus(_box.CaretIndex);

        // EDIT-02: сессия автосохранения и таймер опроса (500 мс);
        // EDIT-03: для «только чтение» сессия не создаётся (автосохранение невозможно)
        _session = _binary || readOnlyAttr ? null : CreateSession();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => OnTimerTick();
        if (_session is not null)
            _timer.Start();
        Closed += (_, _) => _timer.Stop();

        KeyDown += OnKeyDown;
    }

    /// <summary>Создаёт сессию по снимку метаданных файла на диске.</summary>
    private EditorSession CreateSession()
    {
        var info = _fs.GetFileInfo(_path);
        return new EditorSession(
            _path,
            info?.Size ?? 0,
            info?.Modified ?? DateTime.MinValue,
            autoSaveIntervalMs: 2000);
    }

    /// <summary>
    /// Тик таймера (EDIT-02): автосохранение по простою либо перезагрузка
    /// при внешнем изменении файла (пока текст не «грязный»).
    /// </summary>
    private void OnTimerTick()
    {
        if (_session is null) return;
        var now = DateTime.Now;

        // Автосохранение: текст «грязный» и правки затихли на интервал
        if (_session.ShouldAutoSave(now))
        {
            Save(automatic: true);
            return;
        }

        // Внешнее изменение: размер/время на диске отличаются от снимка
        if (!_session.IsDirty)
        {
            var info = _fs.GetFileInfo(_path);
            if (info is null) return; // файл удалён — молча ждём
            if (_session.IsExternallyModified(info.Size, info.Modified))
                ReloadFromDisk();
        }
    }

    /// <summary>Перезагружает текст с диска (внешнее изменение, EDIT-02).</summary>
    private void ReloadFromDisk()
    {
        _reloading = true;
        try
        {
            var preview = ChunkedTextReader.Read(_fs, _path);
            _box.Text = preview.Text;
            _encoding = preview.Encoding;
            _hasBom = preview.HasBom;
            _eol = EolDetector.Detect(preview.Text); // VIEW-03: EOL перечитанного файла
            var info = _fs.GetFileInfo(_path);
            _session?.MarkSaved(info?.Size ?? 0, info?.Modified ?? DateTime.MinValue, DateTime.Now);
            _status.Text = $"Файл изменён извне — перезагружен {DateTime.Now:HH:mm:ss}";
            _status.Foreground = Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            _status.Text = $"Не удалось перечитать файл: {ex.Message}";
            _status.Foreground = Brushes.Firebrick;
        }
        finally
        {
            _reloading = false;
        }
    }

    /// <summary>Ctrl+S — сохранить файл; Ctrl+F — показать поиск (EDIT-01).</summary>
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            Save();
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _searchBox.IsVisible = !_searchBox.IsVisible;
            if (_searchBox.IsVisible) _searchBox.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Ищет следующее вхождение строки поиска и выделяет его.</summary>
    private void FindNext()
    {
        var needle = _searchBox.Text ?? string.Empty;
        var text = _box.Text ?? string.Empty;
        if (needle.Length == 0) return;
        var from = _box.SelectionEnd >= text.Length ? 0 : _box.SelectionEnd;
        var index = EditorText.Find(text, needle, from);
        if (index < 0) index = EditorText.Find(text, needle, 0);
        if (index < 0)
        {
            _status.Text = $"Не найдено: {needle}";
            _status.Foreground = Brushes.Firebrick;
            return;
        }
        _box.SelectionStart = index;
        _box.SelectionEnd = index + needle.Length;
        var (line, _) = EditorText.GetLineColumn(text, index);
        _status.Text = $"Найдено: строка {line}";
        _status.Foreground = Brushes.Gray;
    }

    /// <summary>Обновляет статус позиции курсора (EDIT-01).</summary>
    private void UpdateCaretStatus(int caret)
    {
        if (_searchBox.IsVisible) return; // строка поиска занята сообщением
        var text = _box.Text ?? string.Empty;
        var (line, column) = EditorText.GetLineColumn(text, caret);
        _status.Text = $"Строка {line}, столбец {column}";
        _status.Foreground = Brushes.Gray;
    }

    /// <summary>Сохраняет текст с исходной кодировкой и BOM (если он был).</summary>
    private void Save(bool automatic = false)
    {
        if (_binary)
        {
            _status.Text = "Бинарный файл нельзя сохранить";
            _status.Foreground = Brushes.Firebrick;
            return;
        }

        try
        {
            // EDIT-03: повторная проверка права записи (атрибут мог появиться после открытия)
            WriteGuard.EnsureWritable(_fs.GetFileInfo(_path));

            var text = _box.Text ?? string.Empty;
            // VIEW-03: запись с исходными переводами строк файла
            var body = _encoding.GetBytes(EolDetector.Convert(text, _eol));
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
            // Обновляем снимок диска: свои изменения не должны считаться внешними
            var info = _fs.GetFileInfo(_path);
            _session?.MarkSaved(info?.Size ?? 0, info?.Modified ?? DateTime.MinValue, DateTime.Now);
            _status.Text = automatic
                ? $"Автосохранено {DateTime.Now:HH:mm:ss} ({text.Length} символов)"
                : $"Сохранено ({text.Length} символов)";
            _status.Foreground = Brushes.SeaGreen;
        }
        catch (Exception ex)
        {
            _status.Text = $"Ошибка сохранения: {ex.Message}";
            _status.Foreground = Brushes.Firebrick;
        }
    }
}