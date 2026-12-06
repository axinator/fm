using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Главное окно: связывает ListBox с моделями панелей, реализует
/// клики/двойной клик, курсор, горячие клавиши, контекстное меню,
/// заголовки сортировки, панель дисков и быстрый фильтр вводом текста.
/// </summary>
public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly FileOperations _ops;

    // Последняя панель под указателем/клавиатурой
    private PanelViewModel? _lastPressedPanel;

    // Состояние быстрого фильтра (ввод текста как в TC)
    private readonly StringBuilder _quickFilter = new();
    private DispatcherTimer? _quickFilterTimer;
    private bool _quickFilterCommitted; // текущее начало совпадает с фильтром

    public MainWindow()
    {
        InitializeComponent();

        var fs = new RealFileSystem();
        _ops = new FileOperations(fs);
        var cwd = Environment.CurrentDirectory;

        // Конфигурация: JSON в %APPDATA%\FiFM / ~/.config/fifm
        var configStore = new JsonConfigStore();
        _vm = new MainViewModel(fs, _ops, new LauncherService(new SystemProcessStarter()),
            cwd, cwd, drives: null, configStore: configStore);
        DataContext = _vm;

        // Диалоги, которые VM вызывает по командам
        _vm.OpenSearchDialog = () => new SearchDialog(_vm, _ops).Show(this);
        _vm.OpenMultiRenameDialog = () => new MultiRenameDialog(_vm, _ops).Show(this);
        _vm.OpenPropertiesDialog = ShowActiveProperties;
        _vm.OpenSettingsDialog = ShowSettings;

        // Применяем сохранённую тему оформления при старте
        ThemeHelper.Apply(_vm.Config.Theme);

        // Перед выходом сохраняем текущее состояние панелей в конфигурацию
        Closing += (_, _) => _vm.CaptureConfig();

        // Заполнение и синхронизация панелей дисков
        SyncDrives();
        _vm.Left.Model.Changed += () => SyncDriveCombo(LeftDrives, _vm.Left);
        _vm.Right.Model.Changed += () => SyncDriveCombo(RightDrives, _vm.Right);

        Loaded += OnLoaded;
    }

    // ===================== Панели и списки =====================

    /// <summary>Инициализация: привязки панелей и списков.</summary>
    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        HookPanel(_vm.Left, LeftList, LeftPathBox, LeftFilterBox, LeftHiddenCheck);
        HookPanel(_vm.Right, RightList, RightPathBox, RightFilterBox, RightHiddenCheck);
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    /// <summary>Связывает ViewModel панели с её элементами управления.</summary>
    private void HookPanel(PanelViewModel vm, ListBox list, TextBox pathBox, TextBox filterBox, CheckBox hidden)
    {
        list.ItemsSource = vm.Items;
        pathBox.Text = vm.CurrentPath;
        filterBox.Text = vm.FilterMask ?? "";
        hidden.IsChecked = vm.ShowHidden;

        // Фильтр и скрытые файлы: обновление по изменению текста/флажка
        filterBox.TextChanged += (_, _) =>
        {
            vm.FilterMask = filterBox.Text;
            _vm.UpdateAll();
        };
        hidden.IsCheckedChanged += (_, _) =>
        {
            vm.ShowHidden = hidden.IsChecked == true;
            _vm.UpdateAll();
        };

        // Двойной клик — открыть/перейти в каталог
        list.DoubleTapped += (_, _) => OpenFromUi(list);

        // Активная панель — та, куда пользователь кликнул или где фокус
        // (иначе F5/F6/Ctrl+C/V работают всегда в левую панель — баг)
        list.GotFocus += (_, _) => SetActivePanel(list);
        pathBox.GotFocus += (_, _) => SetActivePanel(list);
        filterBox.GotFocus += (_, _) => SetActivePanel(list);
        hidden.IsCheckedChanged += (_, _) => SetActivePanel(list);
    }

    /// <summary>
    /// Делает панель, элемент которой получил фокус/клик, активной
    /// (используется командами F5/F6, Ctrl+C/X/V, вставкой и т.д.).
    /// </summary>
    private void SetActivePanel(object control)
    {
        var isLeft = ReferenceEquals(control, LeftList) || ReferenceEquals(LeftPathBox, control) ||
                     ReferenceEquals(LeftFilterBox, control) || ReferenceEquals(LeftHiddenCheck, control);
        _vm.CursorInLeftPanel = isLeft;
        _lastPressedPanel = isLeft ? _vm.Left : _vm.Right;
    }

    /// <summary>
    /// Двойной клик по элементу: «..» — вверх, каталог — навигация, файл — запуск.
    /// </summary>
    private void OpenFromUi(ListBox list)
    {
        if (list.SelectedItem is not FileEntry entry) return;
        _vm.OpenEntry(entry);
        SyncSelectionFromUi();
    }

    // ===================== Курсор и выделение =====================

    /// <summary>
    /// Определяет панель под курсором при нажатии и синхронизирует
    /// выделение ListBox с моделью панели (для горячих клавиш).
    /// </summary>
    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is ListBox list)
        {
            // Клик делает панель активной до синхронизации выделения
            SetActivePanel(list);
            SyncSelectionFromUi();
            // Открываем диалоги для активной панели
            _vm.OpenPropertiesDialog = ShowActiveProperties;
        }
    }

    /// <summary>Обработка клавиш на списке: Enter, Space, быстрый фильтр.</summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not ListBox list) return;
        var panel = ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;

        // Enter — открыть выбранный элемент
        if (e.Key is Key.Enter or Key.Return)
        {
            if (list.SelectedItem is FileEntry entry)
            {
                _vm.OpenEntry(entry);
                SyncSelectionFromUi();
            }
            e.Handled = true;
            return;
        }

        // Space — переключить выделение элемента (как в TC, без перехода вниз)
        if (e.Key == Key.Space && list.SelectedItem is FileEntry item && !item.IsParent)
        {
            if (panel.Model.SelectedPaths.Contains(item.FullPath))
                panel.Model.SelectedPaths.Remove(item.FullPath);
            else
                panel.Model.SelectedPaths.Add(item.FullPath);
            SyncSelectionFromUi();
            e.Handled = true;
            return;
        }

        // Быстрый фильтр вводом текста (буквы/цифры/.* без модификаторов)
        var ch = GetQuickFilterChar(e);
        if (ch is not null)
        {
            StartQuickFilter(panel, ch.Value);
            e.Handled = true;
        }
    }

    /// <summary>Возвращает символ быстрого фильтра, если клавиша — печатаемый символ без модификаторов.</summary>
    private static char? GetQuickFilterChar(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return null;
        // Буквы A-Z и цифры D0-D9, точка и звёздочка — рабочие символы маски
        if (e.Key >= Key.A && e.Key <= Key.Z) return (char)('a' + (e.Key - Key.A));
        if (e.Key >= Key.D0 && e.Key <= Key.D9) return (char)('0' + (e.Key - Key.D0));
        return e.Key switch
        {
            Key.OemPeriod => '.',
            _ => null,
        };
    }

    /// <summary>Начинает (или продолжает) сессию быстрого фильтра панели.</summary>
    private void StartQuickFilter(PanelViewModel panel, char ch)
    {
        // Если фильтр уже применён и пользователь продолжает ввод — заменяем фильтр
        if (_quickFilterCommitted)
        {
            _quickFilter.Clear();
            _quickFilterCommitted = false;
        }
        _quickFilter.Append(ch);

        // Таймер: через 800 мс без ввода фильтр применяется
        _quickFilterTimer?.Stop();
        _quickFilterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _quickFilterTimer.Tick += (_, _) =>
        {
            _quickFilterTimer?.Stop();
            panel.FilterMask = _quickFilter.ToString();
            _quickFilterCommitted = true;
            _vm.UpdateAll();
        };
        _quickFilterTimer.Start();
    }

    /// <summary>Копирует выделение UI в модель активной панели.</summary>
    private void SyncSelectionFromUi()
    {
        var panel = _lastPressedPanel ?? _vm.Active;
        var list = ReferenceEquals(panel, _vm.Left) ? LeftList : RightList;

        // Синхронизируем выделение: UI -> модель
        panel.Model.SelectedPaths.Clear();
        if (list.SelectedItems is { } sel)
            foreach (var item in sel.OfType<FileEntry>())
                panel.Model.SelectedPaths.Add(item.FullPath);
    }

    /// <summary>После навигации синхронизирует поля ввода панелей.</summary>
    private void SyncUiInputs()
    {
        LeftPathBox.Text = _vm.Left.CurrentPath;
        RightPathBox.Text = _vm.Right.CurrentPath;
        LeftFilterBox.Text = _vm.Left.FilterMask ?? "";
        RightFilterBox.Text = _vm.Right.FilterMask ?? "";
        LeftHiddenCheck.IsChecked = _vm.Left.ShowHidden;
        RightHiddenCheck.IsChecked = _vm.Right.ShowHidden;
    }

    /// <summary>Копирует выделение модели в список UI.</summary>
    private void SyncUiSelectionSetter()
    {
        // Выбор отображается через ListBox.SelectedItems — здесь можно расширить при необходимости
    }

    // ===================== Заголовки сортировки =====================

    /// <summary>Клик по заголовку колонки: сортировка активной панели по столбцу.</summary>
    private void OnSortHeaderClicked(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TextBlock { Tag: string tag }) return;
        if (!Enum.TryParse<SortColumn>(tag, out var column)) return;

        // Определяем панель по курсору (заголовки левой/правой колонки)
        var panel = IsLeftSide(e) ? _vm.Left : _vm.Right;
        if (panel.SortColumn == column)
            panel.SortDirection = panel.SortDirection == SortDirection.Ascending
                ? SortDirection.Descending : SortDirection.Ascending;
        else
        {
            panel.SortColumn = column;
            panel.SortDirection = SortDirection.Ascending;
        }
        _vm.UpdateAll();
    }

    /// <summary>Определяет, находится ли курсор в левой половине окна.</summary>
    private bool IsLeftSide(PointerPressedEventArgs e)
    {
        var point = e.GetPosition(this);
        return point.X < Bounds.Width / 2;
    }

    // ===================== Панель дисков =====================

    /// <summary>Заполняет оба комбобокса дисков и выбирает текущие.</summary>
    private void SyncDrives()
    {
        var drives = _vm.Drives;
        LeftDrives.ItemsSource = drives;
        RightDrives.ItemsSource = drives;
        SyncDriveCombo(LeftDrives, _vm.Left);
        SyncDriveCombo(RightDrives, _vm.Right);
    }

    /// <summary>Выбирает в комбобоксе диск, соответствующий пути панели.</summary>
    private static void SyncDriveCombo(ComboBox combo, PanelViewModel panel)
    {
        if (combo.ItemsSource is not IReadOnlyList<DriveItem> drives) return;
        var index = DriveService.FindDriveIndex(panel.CurrentPath, drives);
        if (index >= 0 && combo.SelectedIndex != index)
            combo.SelectedIndex = index;
    }

    /// <summary>Смена диска в комбобоксе: навигация соответствующей панели.</summary>
    private void OnDrivesSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || combo.SelectedItem is not DriveItem drive) return;
        var panel = ReferenceEquals(combo, LeftDrives) ? _vm.Left : _vm.Right;
        try
        {
            panel.Model.NavigateTo(drive.Path);
        }
        catch (DirectoryNotFoundException)
        {
            // Диск отключён — отменяем выбор без навигации
            SyncDriveCombo(ReferenceEquals(combo, LeftDrives) ? LeftDrives : RightDrives,
                ReferenceEquals(combo, LeftDrives) ? _vm.Left : _vm.Right);
        }
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    // ===================== Контекстное меню =====================

    /// <summary>«Открыть» в контекстном меню: открывает единственный выделенный элемент.</summary>
    private void OnCtxOpen(object? sender, RoutedEventArgs e)
    {
        _vm.OpenSelectedEntry();
        SyncSelectionFromUi();
    }

    /// <summary>Свойства единственного выделенного элемента (Alt+Enter).</summary>
    private void ShowActiveProperties()
    {
        var entry = _vm.Active.Model.SelectedPaths.Count == 1
            ? _vm.Active.Model.Entries.FirstOrDefault(x =>
                string.Equals(x.FullPath, _vm.Active.Model.SelectedPaths.Single(),
                    OperatingSystem.IsWindows()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal))
            : null;
        if (entry is not null)
            UiHelpers.ShowProperties(entry);
    }

    // ===================== Навигация и прочие обработчики =====================

    /// <summary>Обработка клавиши Tab (переключение панелей) на уровне окна.</summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        // Tab уже обработан KeyBinding; здесь можно расширить при необходимости
    }

    /// <summary>Ввод пути в textbox и переход по Enter.</summary>
    private void OnPathKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox box) return;
        var panel = ReferenceEquals(box, LeftPathBox) ? _vm.Left : _vm.Right;
        if (Directory.Exists(box.Text))
        {
            try { panel.Model.NavigateTo(box.Text); }
            catch (DirectoryNotFoundException) { }
        }
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    private void OnBrowseLeft(object? s, RoutedEventArgs e) => Browse(_vm.Left);
    private void OnBrowseRight(object? s, RoutedEventArgs e) => Browse(_vm.Right);

    /// <summary>Открывает системный диалог выбора каталога и переходит к нему.</summary>
    private async void Browse(PanelViewModel vm)
    {
        try
        {
            var options = new FolderPickerOpenOptions
            {
                Title = "Выберите каталог",
                AllowMultiple = false,
            };
            if (Directory.Exists(vm.CurrentPath))
                options.SuggestedStartLocation =
                    await StorageProvider.TryGetFolderFromPathAsync(vm.CurrentPath);

            var folders = await StorageProvider.OpenFolderPickerAsync(options);
            if (folders.Count > 0)
            {
                vm.Model.NavigateTo(folders[0].Path.LocalPath);
                _vm.UpdateAll();
                SyncSelectionFromUi();
            }
        }
        catch (Exception)
        {
            // Диалог отменён или недоступен — ничего не меняем
        }
    }

    private void OnHome(object? s, RoutedEventArgs e)
    {
        var roots = new RealFileSystem().GetRoots();
        if (roots.Count > 0)
        {
            _vm.Active.Model.NavigateTo(roots[0]);
            _vm.UpdateAll();
            SyncSelectionFromUi();
        }
    }

    // ===================== Меню: настройки и выход =====================

    /// <summary>Меню → Настройки… (F9): открывает диалог конфигурации.</summary>
    private void ShowSettings()
    {
        var dialog = new SettingsDialog(_vm)
        {
            // После применения обновляем поля панелей и списки
            Applied = () => { SyncUiInputs(); _vm.UpdateAll(); SyncSelectionFromUi(); },
        };
        dialog.Show(this);
    }

    /// <summary>Обработчик пункта меню «Настройки…».</summary>
    private void OnSettingsClicked(object? sender, RoutedEventArgs e) => ShowSettings();

    /// <summary>Обработчик пункта меню «Выход» (конфигурация сохранится в Closing).</summary>
    private void OnExitClicked(object? sender, RoutedEventArgs e) => Close();
}
