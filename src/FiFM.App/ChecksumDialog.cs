using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using FiFM.Core;

namespace FiFM.App;

/// <summary>Строка таблицы результатов контрольных сумм.</summary>
public sealed class ChecksumRow
{
    /// <summary>Путь файла.</summary>
    public string Path { get; init; } = string.Empty;

    /// <summary>Хеш (вычисленный или ожидаемый).</summary>
    public string Hash { get; init; } = string.Empty;

    /// <summary>Статус для проверки (пусто — простое вычисление).</summary>
    public ChecksumStatus? Status { get; init; }
}

/// <summary>
/// Диалог контрольных сумм (этап 17, аналог TC Checksum Files):
/// вычисление MD5/SHA1/SHA256 для выделенных файлов, генерация
/// md5-списков и проверка файлов по списку «hash  путь».
/// </summary>
public sealed class ChecksumDialog : Window
{
    private readonly ChecksumService _service;
    private readonly ObservableCollection<ChecksumRow> _rows = new();
    private readonly ComboBox _algorithm = new();
    private readonly TextBox _status = new() { IsReadOnly = true };

    /// <summary>Создаёт диалог для списка файлов активной панели.</summary>
    /// <param name="filePaths">Пути выделенных файлов.</param>
    /// <param name="fileSystem">Провайдер ФС панели (VFS-01: сервисы работают через IFileSystem).</param>
    public ChecksumDialog(IReadOnlyList<string> filePaths, IFileSystem? fileSystem = null)
    {
        _service = new ChecksumService(fileSystem);
        Title = "Контрольные суммы";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 640;
        MinHeight = 320;

        _algorithm.ItemsSource = Enum.GetValues<ChecksumAlgorithm>();
        _algorithm.SelectedIndex = 0;

        var table = new ItemsControl { ItemsSource = _rows, MaxHeight = 260 };
        table.ItemTemplate = new FuncDataTemplate<ChecksumRow>((row, _) => BuildRow(row));

        var scroll = new ScrollViewer
        {
            Content = table,
            MaxHeight = 260,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        var calc = MakeButton("Вычислить", isDefault: true);
        calc.Click += (_, _) => Compute(filePaths);
        var gen = MakeButton("Сохранить список…", isDefault: false);
        gen.Click += (_, _) => SaveList();
        var verify = MakeButton("Проверить по списку…", isDefault: false);
        verify.Click += (_, _) => VerifyByList();
        var close = MakeButton("Закрыть", isDefault: false);
        close.IsCancel = true;
        close.Click += (_, _) => Close();

        _status.Text = filePaths.Count == 0
            ? "Нет выделенных файлов"
            : $"Файлов: {filePaths.Count}";

        Content = new DockPanel
        {
            Margin = new Thickness(12),
            LastChildFill = true,
            Children =
            {
                scroll,
            },
        };
        var topPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 8),
            Children = { calc, gen, verify, close, new TextBlock { Text = "Алгоритм:", VerticalAlignment = VerticalAlignment.Center }, _algorithm },
        };
        DockPanel.SetDock(topPanel, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        ((DockPanel)Content).Children.Add(topPanel);
        ((DockPanel)Content).Children.Add(_status);
    }

    /// <summary>Строка таблицы: путь | хеш | статус.</summary>
    private static Control BuildRow(ChecksumRow r)
    {
        var status = r.Status switch
        {
            ChecksumStatus.Ok => "OK",
            ChecksumStatus.Mismatch => "НЕ СОВПАДАЕТ",
            ChecksumStatus.Missing => "нет файла",
            ChecksumStatus.Error => "ошибка",
            _ => string.Empty,
        };
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("360,Auto,*"),
        };
        grid.Children.Add(new TextBlock { Text = r.Path, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) });
        grid.Children.Add(new TextBlock { Text = r.Hash, FontFamily = UiHelpers.MonoFont, Margin = new Thickness(0, 0, 8, 0) });
        grid.Children.Add(new TextBlock { Text = status, Margin = new Thickness(8, 0, 0, 0) });
        return grid;
    }

    /// <summary>Вычисляет суммы всех файлов списка.</summary>
    private void Compute(IReadOnlyList<string> paths)
    {
        _rows.Clear();
        var algorithm = (ChecksumAlgorithm)_algorithm.SelectedItem!;
        var errors = 0;
        foreach (var path in paths)
        {
            try
            {
                var hash = _service.HashFile(path, algorithm);
                _rows.Add(new ChecksumRow { Path = path, Hash = hash });
            }
            catch (Exception ex)
            {
                errors++;
                _rows.Add(new ChecksumRow
                {
                    Path = path,
                    Hash = ex.Message,
                    Status = ChecksumStatus.Error,
                });
            }
        }
        _status.Text = errors == 0
            ? $"Вычислено: {_rows.Count}"
            : $"Вычислено: {_rows.Count - errors}, ошибок: {errors}";
    }

    /// <summary>Сохраняет сгенерированный md5-список через диалог сохранения.</summary>
    private async void SaveList()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Сохранить список контрольных сумм",
            SuggestedFileName = "checksums.md5",
            DefaultExtension = "md5",
            FileTypeChoices =
            [
                new FilePickerFileType("Списки контрольных сумм") { Patterns = ["*.md5", "*.txt"] },
            ],
        });
        if (file is null) return;

        var algorithm = (ChecksumAlgorithm)_algorithm.SelectedItem!;
        var path = file.TryGetLocalPath() ?? file.Path.LocalPath;
        var paths = _rows.Select(r => r.Path).Where(p => p.Length > 0 && File.Exists(p)).ToList();
        try
        {
            await File.WriteAllTextAsync(path, _service.GenerateList(paths, algorithm));
            _status.Text = $"Список сохранён: {path}";
        }
        catch (Exception ex)
        {
            _status.Text = "Ошибка сохранения: " + ex.Message;
        }
    }

    /// <summary>Проверяет файлы из выбранного списка «hash  путь».</summary>
    private async void VerifyByList()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите файл со списком контрольных сумм",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Списки контрольных сумм") { Patterns = ["*.md5", "*.sha1", "*.sha256", "*.txt"] },
            ],
        });
        var file = files.Count > 0 ? files[0] : null;
        if (file is null) return;
        var listPath = file.TryGetLocalPath() ?? file.Path.LocalPath;

        var algorithm = (ChecksumAlgorithm)_algorithm.SelectedItem!;
        try
        {
            var content = await File.ReadAllTextAsync(listPath);
            var results = _service.VerifyList(content, algorithm, baseDir: Path.GetDirectoryName(listPath));
            _rows.Clear();
            foreach (var r in results)
            {
                _rows.Add(new ChecksumRow
                {
                    Path = r.Path,
                    Hash = r.Status == ChecksumStatus.Ok ? r.Actual : r.Expected,
                    Status = r.Status,
                });
            }
            var ok = results.Count(x => x.Status == ChecksumStatus.Ok);
            _status.Text = $"Проверено: {results.Count}, совпало: {ok}";
        }
        catch (Exception ex)
        {
            _status.Text = "Ошибка чтения списка: " + ex.Message;
        }
    }

    /// <summary>Создаёт кнопку с единым отступом.</summary>
    private static Button MakeButton(string text, bool isDefault) => new()
    {
        Content = text,
        MinWidth = 110,
        IsDefault = isDefault,
    };
}