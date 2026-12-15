using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// ViewModel одной панели файлового менеджера:
/// обёртка над <see cref="PanelModel"/> с уведомлениями для Avalonia.
/// </summary>
public sealed class PanelViewModel : INotifyPropertyChanged
{
    private readonly PanelModel _model;
    private string _statusText = string.Empty;

    public PanelViewModel(IFileSystem fs, PanelModel model)
    {
        _model = model;
        // Корзина (OPS-04): бэкенд определяется по ОС; для не поддерживаемых
        // ОС FileOperations откатывается к безвозвратному удалению
        Operations = new FileOperations(fs, new FiFM.Core.Trash.TrashService(fs));
        _model.Changed += () => Refresh();
        Items.Clear();
        Refresh();
    }

    /// <summary>Элементы панели для привязки к списку в UI (обёртки <see cref="RowModel"/>).</summary>
    public ObservableCollection<RowModel> Items { get; } = [];

    /// <summary>Раскладка столбцов панелей (общая для обеих панелей).</summary>
    public ColumnLayout Columns { get; } = new();

    /// <summary>Правила подсветки имён файлов.</summary>
    public IReadOnlyList<HighlightRule> HighlightRules { get; set; } = [];

    /// <summary>Текущий путь панели.</summary>
    public string CurrentPath => _model.CurrentPath;

    /// <summary>Столбец/направление сортировки (используется MainWindow).</summary>
    public SortColumn SortColumn { get; set; } = SortColumn.Name;
    public SortDirection SortDirection { get; set; } = SortDirection.Ascending;

    /// <summary>Сортирует элементы списка на месте (перестраивает Items).</summary>
    public void ApplySort()
    {
        var sorted = EntrySorter.Sort(_model.Entries, SortColumn, SortDirection);
        RebuildItems(sorted);
    }

    /// <summary>Пересобирает Items: «..» + отсортированные элементы (с подсветкой).</summary>
    private void RebuildItems(IReadOnlyList<FileEntry> sorted)
    {
        Items.Clear();
        // Стиль Total Commander: «..» первым, если есть родительский каталог
        if (_model.HasParentDirectory)
            Items.Add(Wrap(FileEntry.ParentEntry));
        // Быстрый фильтр (PNL-11): отсекает записи по словам в имени.
        var visible = QuickFilter.Apply(sorted, _quickQuery);
        foreach (var e in visible) Items.Add(Wrap(e));
    }

    /// <summary>Оборачивает элемент в строку панели с подсветкой по правилам.</summary>
    private RowModel Wrap(FileEntry entry)
    {
        var row = new RowModel(entry);
        var color = HighlightEvaluator.GetColor(entry, HighlightRules);
        if (color is not null && Avalonia.Media.Color.TryParse(color, out var parsed))
            row.Foreground = parsed;
        return row;
    }

    /// <summary>Строка состояния панели (выделение, место).</summary>
    public string StatusText { get => _statusText; set { _statusText = value; OnPropertyChanged(); } }

    /// <summary>Показывать скрытые файлы.</summary>
    public bool ShowHidden
    {
        get => _model.ShowHidden;
        set { _model.ShowHidden = value; _model.Refresh(); }
    }

    /// <summary>Маска фильтра; пустая строка — без фильтра.</summary>
    public string? FilterMask
    {
        get => _model.FilterMask;
        set { _model.FilterMask = string.IsNullOrWhiteSpace(value) ? null : value.Trim(); _model.Refresh(); }
    }

    private string _quickQuery = string.Empty;

    /// <summary>
    /// Строка быстрого фильтра (PNL-11): слова через пробел, «-слово» — исключение.
    /// Применяется поверх отсортированного списка при перестроении Items.
    /// </summary>
    public string QuickQuery
    {
        get => _quickQuery;
        set
        {
            if (_quickQuery == value) return;
            _quickQuery = value ?? string.Empty;
            Refresh();
        }
    }

    /// <summary>Модель панели (доступ для операций).</summary>
    public PanelModel Model => _model;

    /// <summary>Файловая система панели (для операций и диалогов: может быть удалённой).</summary>
    public IFileSystem FileSystem => _model.FileSystem;

    /// <summary>Файловые операции этой панели (используют её файловую систему).</summary>
    public FileOperations Operations { get; }

    /// <summary>
    /// Перечитывает каталог и обновляет ObservableCollection (с сортировкой и «..»).
    /// </summary>
    public void Refresh()
    {
        RebuildItems(EntrySorter.Sort(_model.Entries, SortColumn, SortDirection));
        OnPropertyChanged(nameof(CurrentPath));
        UpdateStatus();
    }

    /// <summary>
    /// Обновляет строку состояния: количество, выделение, свободное место.
    /// Формулировки — через AccessibilityDescriber (UI-05): корректная
    /// русская плюрализация и описание выделения для скринридеров
    /// (live-регион StatusText в MainWindow).
    /// </summary>
    public void UpdateStatus()
    {
        var sel = _model.SelectedPaths.Count;
        var total = _model.Entries.Count;
        var itemWord = AccessibilityDescriber.Pluralize(total, "элемент", "элемента", "элементов");
        var size = sel > 0
            ? $"; выбрано: {_model.GetSelectionSize()} ({FileEntry.FormatSize(_model.GetSelectionSize())})"
            : string.Empty;
        // Для архивов свободное место не показываем (путь виртуальный)
        var free = FiFM.Core.Archives.ArchivePath.IsArchive(_model.CurrentPath)
            ? string.Empty
            : "; свободно: " + SafeFreeSpace(_model.CurrentPath);
        var selection = sel > 0
            ? "; " + AccessibilityDescriber.DescribeSelection(sel, total).ToLowerInvariant()
            : string.Empty;
        StatusText = $"{total} {itemWord}{selection}{size}{free}";
    }

    /// <summary>Свободное место по пути; при ошибке — пустая строка.</summary>
    private string SafeFreeSpace(string path)
    {
        try { return FileEntry.FormatSize(Model.FileSystem.GetFreeSpace(path)); }
        catch (Exception) { return "н/д"; }
    }

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
