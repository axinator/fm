using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Selection;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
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

    // Защита от побочных эффектов при программной установке значений полей
    // (смена вкладки/применение диалога не должна менять активную панель)
    private bool _guardUiEvents;

    // Состояние drag&drop (межпанельное перетаскивание в стиле TC/MC)
    private PanelViewModel? _dragSourcePanel;
    private FileEntry? _dragCandidate;
    private Point _dragStart;
    private PointerPressedEventArgs? _dragPressedArgs; // для запуска DoDragDropAsync

    // Расширенное выделение (PNL-10): якорь диапазона Shift и флаг зажатого Shift
    private string? _selectAnchor;
    private bool _shiftPressed;

    /// <summary>Файловая система приложения (для диалога дерева каталогов).</summary>
    private readonly IFileSystem _fs;

    /// <summary>Менеджер плагинов (этап 16): загрузки из каталога plugins/ рядом с exe.</summary>
    private readonly FiFM.Core.Plugins.PluginManager _plugins = new();

    /// <summary>Реестр горячих клавиш (UI-03): переопределения и пресеты.</summary>
    private readonly HotkeyRegistry _hotkeys = new();

    /// <summary>Кэш отражённых свойств-команд MainViewModel для сбороки привязок.</summary>
    private static readonly System.Reflection.PropertyInfo[] CommandProperties =
    [
        .. typeof(MainViewModel).GetProperties()
            .Where(p => p.CanRead && typeof(System.Windows.Input.ICommand).IsAssignableFrom(p.PropertyType)),
    ];

    /// <summary>Формат переносимых данных: массив путей FiFM (внутрипроцессный).</summary>
    private static readonly DataFormat<string[]> FiFMPathsFormat =
        DataFormat.CreateInProcessFormat<string[]>("FiFM/Paths");

    public MainWindow()
    {
        InitializeComponent();

        var fs = new RealFileSystem();
        _fs = fs;
        _ops = new FileOperations(fs, new FiFM.Core.Trash.TrashService(fs));
        var cwd = Environment.CurrentDirectory;

        // Конфигурация (OS-05): портативный режим — каталог config рядом с exe,
        // иначе %APPDATA%\FiFM / ~/.config/fifm
        var appDir = AppContext.BaseDirectory;
        var resolution = FiFM.Core.PortableConfigLocator.Resolve(
            Environment.GetCommandLineArgs(), appDir, FiFM.Core.JsonConfigStore.ConfigDirectory);
        var configStore = new JsonConfigStore(
            Path.Combine(resolution.ConfigDirectory, "config.json"));
        _vm = new MainViewModel(fs, _ops, new LauncherService(new SystemProcessStarter()),
            cwd, cwd, drives: null, configStore: configStore);
        DataContext = _vm;

        // Диалоги, которые VM вызывает по командам
        _vm.OpenSearchDialog = () =>
        {
            var dialog = new SearchDialog(_vm, _ops);
            // SRCH-02: сохраняем профили поиска в конфигурацию после закрытия
            dialog.Closed += (_, _) =>
            {
                dialog.PersistProfiles();
                _vm.CaptureConfig();
            };
            dialog.Show(this);
        };
        _vm.OpenSearchReplaceDialog = () =>
        {
            // SRCH-05: Ctrl+Shift+F — поиск и замена; открываем диалог поиска,
            // вкладка «Замена» выбирается клавишей внутри диалога
            var dialog = new SearchDialog(_vm, _ops);
            dialog.Closed += (_, _) =>
            {
                dialog.PersistProfiles();
                _vm.CaptureConfig();
            };
            dialog.Show(this);
        };
        _vm.OpenMultiRenameDialog = () => new MultiRenameDialog(_vm, _ops).Show(this);
        _vm.OpenPropertiesDialog = ShowActiveProperties;
        _vm.OpenSettingsDialog = ShowSettings;
        _vm.OpenTreeDialog = ShowTreeDialog;
        _vm.OpenFlatViewDialog = ShowFlatViewDialog;
        _vm.OpenHotlistDialog = ShowHotlistDialog;
        _vm.OpenSyncDialog = ShowSyncDialog;
        _vm.OpenDiffDialog = ShowDiffDialog;
        _vm.OpenViewerDialog = ShowViewerDialog;
        _vm.OpenEditorDialog = ShowEditorDialog;
        _vm.OpenConnectDialog = ShowConnectDialog;
        _vm.OpenPermissionsDialog = ShowPermissionsDialog;
        _vm.OpenDatesDialog = ShowDatesDialog;
        _vm.OpenAttributesDialog = ShowAttributesDialog;
        _vm.OpenShowInExplorer = ShowInExplorer;
        _vm.OpenChecksumDialog = ShowChecksumDialog;
        _vm.OpenPluginsDialog = ShowPluginsDialog;
        _vm.ToggleCommandBar = ToggleCommandBar;
        _vm.ToggleQuickView = ToggleQuickView;
        _vm.ToggleInfoPanel = ToggleInfoPanel;
        _vm.OpenCommandPaletteDialog = ShowCommandPaletteDialog;
        _vm.OpenHotkeysDialog = ShowHotkeysDialog;

        // Горячие клавиши (UI-03): переопределения из конфига + динамическая
        // сборка привязок окна из реестра (замещает статические KeyBindings)
        _hotkeys.ImportOverrides(_vm.Config.HotkeyOverrides);
        RebuildKeyBindings();

        // Плагины из каталога plugins/ рядом с исполняемым файлом (этап 16)
        try
        {
            var exeDir = AppContext.BaseDirectory;
            _plugins.LoadFromDirectory(Path.Combine(exeDir, "plugins"));
        }
        catch (Exception)
        {
            // Ошибка загрузки плагинов не должна мешать запуску FiFM
        }

        // Применяем сохранённую тему оформления при старте
        ThemeHelper.Apply(_vm.Config.Theme);

        // Динамический заголовок окна (UI-08) и масштаб Ctrl+колесо (UI-06/UI-07)
        _vm.Left.Model.Changed += UpdateWindowTitle;
        _vm.Right.Model.Changed += UpdateWindowTitle;
        _vm.TabSet.Changed += UpdateWindowTitle;
        AddHandler(InputElement.PointerWheelChangedEvent, OnPointerWheelZoom);
        UpdateWindowTitle();
        ApplyUiScale();

        // Перед выходом сохраняем текущее состояние панелей в конфигурацию
        Closing += (_, _) => _vm.CaptureConfig();

        // Заполнение и синхронизация панелей дисков
        SyncDrives();
        _vm.Left.Model.Changed += () => SyncDriveCombo(LeftDrives, _vm.Left);
        _vm.Right.Model.Changed += () => SyncDriveCombo(RightDrives, _vm.Right);

        // Панель вкладок: перестроение при добавлении/закрытии/переключении
        _vm.TabSet.Changed += OnTabSetChanged;

        Loaded += OnLoaded;
        // Контекстное меню не наследует DataContext окна автоматически:
        // привязываем его к MainViewModel явно, иначе все команды в меню = null
        if (PanelContextMenu is not null) PanelContextMenu.DataContext = _vm;
    }

    // ===================== Панели и списки =====================

    /// <summary>Инициализация: привязки панелей и списков.</summary>
    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        HookPanel(_vm.Left, LeftList, LeftPathBox, LeftFilterBox, LeftHiddenCheck);
        HookPanel(_vm.Right, RightList, RightPathBox, RightFilterBox, RightHiddenCheck);
        BuildPanelColumns();
        _vm.Left.Columns.Changed += BuildPanelColumns;
        _vm.Right.Columns.Changed += BuildPanelColumns;
        RebuildTabStrip();
        RebuildButtonBarPanel(); // панель кнопок пользователя (CMD-04)
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    // ===================== Вкладки панелей =====================

    /// <summary>Набор вкладок изменился: перестроить вкладку, синхронизировать панели.</summary>
    private void OnTabSetChanged()
    {
        RebuildTabStrip();
        SyncUiInputs();
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    // ===================== Заголовок и масштаб (UI-06, UI-07, UI-08) =====================

    private double _uiScale = 1.0;
    private double _baseFontSize;

    /// <summary>Динамический заголовок окна: активная панель и её путь (UI-08).</summary>
    private void UpdateWindowTitle()
    {
        var path = _vm.Active.Model.CurrentPath;
        Title = $"FiFM — {path}";
    }

    /// <summary>Ctrl + колесо мыши — масштаб шрифта панелей (UI-06/UI-07).</summary>
    private void OnPointerWheelZoom(object? sender, Avalonia.Input.PointerWheelEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!ctrl) return;
        var direction = e.Delta.Y > 0 ? 1 : -1;
        var next = FiFM.Core.UiDensity.Zoom(_uiScale, direction);
        if (Math.Abs(next - _uiScale) < 1e-9) return;
        _uiScale = next;
        ApplyUiScale();
        e.Handled = true;
    }

    /// <summary>Применяет текущий масштаб к спискам панелей (UI-06).</summary>
    private void ApplyUiScale()
    {
        if (_baseFontSize <= 0 && LeftList is not null) _baseFontSize = LeftList.FontSize;
        if (_baseFontSize <= 0) return;
        var size = _baseFontSize * _uiScale;
        var list = LeftList;
        if (list is not null) list.FontSize = size;
        var right = RightList;
        if (right is not null) right.FontSize = size;
    }

    /// <summary>
    /// Строит панель вкладок: кнопка-заголовок на вкладку (щелчок — переключение),
    /// крестик закрытия (если вкладок больше одной) и кнопка «+» (новая вкладка).
    /// </summary>
    private void RebuildTabStrip()
    {
        TabStrip.Children.Clear();
        var count = _vm.TabSet.Count;
        for (int i = 0; i < count; i++)
        {
            int index = i;
            var isActive = index == _vm.TabSet.ActiveIndex;

            var title = new Button
            {
                Content = _vm.GetTabTitle(index),
                Padding = new Thickness(12, 5, 12, 5),
                FontWeight = isActive ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal,
            };
            title.Click += (_, _) => _vm.SelectTab(index);

            var holder = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 0,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            };
            holder.Children.Add(title);
            if (count > 1)
            {
                var close = new Button
                {
                    Content = "×",
                    Padding = new Thickness(6, 5, 6, 5),
                };
                ToolTip.SetTip(close, "Закрыть вкладку (Ctrl+W)");
                close.Click += (_, _) => _vm.CloseTab(index);
                holder.Children.Add(close);
            }
            TabStrip.Children.Add(holder);
        }

        var add = new Button
        {
            Content = "+",
            Padding = new Thickness(10, 5, 10, 5),
        };
        ToolTip.SetTip(add, "Новая вкладка (Ctrl+Shift+N)");
        add.Click += (_, _) => _vm.NewTabCommand.Execute(null);
        TabStrip.Children.Add(add);
    }

    /// <summary>
    /// Строит заголовки и шаблон элементов из раскладки столбцов
    /// (динамические колонки в стиле TC «columns file»).
    /// </summary>
    private void BuildPanelColumns()
    {
        // Шаблоны строк строятся отдельно для каждой панели из её раскладки
        // (общий снимок раскладки терял бы столбцы левой панели)
        var leftColumns = BuildPanelHeader(LeftHeaderGrid, _vm.Left);
        var rightColumns = BuildPanelHeader(RightHeaderGrid, _vm.Right);
        LeftList.ItemTemplate = BuildRowTemplate(leftColumns);
        RightList.ItemTemplate = BuildRowTemplate(rightColumns);
    }

    /// <summary>Создаёт шаблон строки панели: иконка + динамические столбцы.</summary>
    private static FuncDataTemplate BuildRowTemplate(IReadOnlyList<ColumnModel> columns)
    {
        var kinds = columns.Select(c => c.Kind).ToArray();
        return new FuncDataTemplate<RowModel>((row, _) =>
        {
            // Avalonia может вызвать построение шаблона с null-данными
            // (пустой список/перестроение): не падаем с NullReferenceException.
            if (row is not RowModel)
                return new Grid();

            var grid = new Grid();
            var defs = new ColumnDefinitions();
            defs.Add(new ColumnDefinition { Width = new GridLength(24) }); // иконка
            foreach (var col in columns)
                defs.Add(new ColumnDefinition { Width = col.Width > 0
                    ? new GridLength(col.Width) : new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions = defs;

            // Иконка (UI-02): настоящая иконка исполняемого файла (Windows),
            // иначе глиф по типу файла (папка/архив/картинка/…)
            Control icon = row.IconSource is { } img
                ? new Image
                {
                    Source = img,
                    Width = 16,
                    Height = 16,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center,
                }
                : new TextBlock
                {
                    Text = row.IconGlyph,
                    VerticalAlignment = VerticalAlignment.Center,
                };
            grid.Children.Add(icon);
            Grid.SetColumn(icon, 0);
            for (int i = 0; i < kinds.Length; i++)
            {
                var cell = new TextBlock
                {
                    Text = row.ColumnText(kinds[i]),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                };
                // Цвет задаём только при наличии правила подсветки:
                // явная запись Foreground = null в Avalonia оставляет текст
                // невидимым (null-кисть вместо цвета темы)
                if (row.Foreground is { } fg)
                    cell.Foreground = new SolidColorBrush(fg);
                Grid.SetColumn(cell, i + 1);
                grid.Children.Add(cell);
            }
            return grid;
        });
    }

    /// <summary>Строит заголовки одной панели по её раскладке (клик — сортировка);
    /// возвращает столбцы для построения шаблона строк этой же панели.</summary>
    private IReadOnlyList<ColumnModel> BuildPanelHeader(Grid headerGrid, PanelViewModel panel)
    {
        headerGrid.Children.Clear();
        var columns = panel.Columns.VisibleColumns.ToList();
        var defs = new ColumnDefinitions();
        defs.Add(new ColumnDefinition { Width = new GridLength(24) }); // под иконку
        foreach (var col in columns)
            defs.Add(new ColumnDefinition { Width = col.Width > 0
                ? new GridLength(col.Width) : new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions = defs;

        for (int i = 0; i < columns.Count; i++)
        {
            var col = columns[i];
            var header = new TextBlock
            {
                Text = col.Title,
                Cursor = Cursor.Parse("Hand"),
                FontWeight = panel.SortColumn == SortColumnFor(col.Kind)
                    ? FontWeight.Bold : FontWeight.Normal,
            };
            Grid.SetColumn(header, i + 1);
            header.PointerPressed += (_, args) => OnSortHeaderClicked(col.Kind, panel, args);
            headerGrid.Children.Add(header);
        }
        return columns;
    }

    /// <summary>Соответствие столбца раскладки и столбца сортировки.</summary>
    private static SortColumn SortColumnFor(ColumnKind kind) => kind switch
    {
        ColumnKind.Name => SortColumn.Name,
        ColumnKind.Size => SortColumn.Size,
        ColumnKind.Modified => SortColumn.Modified,
        ColumnKind.Extension => SortColumn.Extension,
        _ => SortColumn.Name, // атрибуты не сортируются — сортировка по имени
    };

    /// <summary>Связывает ViewModel панели с её элементами управления.</summary>
    private void HookPanel(PanelViewModel vm, ListBox list, TextBox pathBox, TextBox filterBox, CheckBox hidden)
    {
        // Обработчики добавляются повторно безопасно: после замены панели
        // (подключение к FTP/SFTP) HookPanel вызывается заново для той же пары
        // элементов управления — новые замыкания ссылаются на новую ViewModel.
        RehookBindings(vm, list, pathBox, filterBox, hidden);

        // События ввода добавляются один раз (при первом вызове)
        if (_hookedLists.Contains(list)) return;
        _hookedLists.Add(list);
        HookPanelEvents(vm, list, pathBox, filterBox, hidden);
    }

    // Списки, для которых уже добавлены обработчики ввода (однократно)
    private readonly HashSet<ListBox> _hookedLists = [];

    // Списки, для которых уже зарегистрирован приём drag&drop
    private readonly HashSet<ListBox> _allowDropLists = [];

    /// <summary>Обновляет привязки данных панели к элементам управления (без обработчиков).</summary>
    private static void RehookBindings(PanelViewModel vm, ListBox list, TextBox pathBox,
        TextBox filterBox, CheckBox hidden)
    {
        list.ItemsSource = vm.Items;
        pathBox.Text = vm.CurrentPath;
        filterBox.Text = vm.FilterMask ?? "";
        hidden.IsChecked = vm.ShowHidden;
    }

    /// <summary>Добавляет обработчики ввода панели (однократная привязка).</summary>
    private void HookPanelEvents(PanelViewModel vm, ListBox list, TextBox pathBox,
        TextBox filterBox, CheckBox hidden)
    {
        // Панель резолвится динамически (_vm.Left/_vm.Right): после замены
        // панели при подключении к FTP/SFTP обработчики работают с новой ViewModel.
        PanelViewModel Resolve() => ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;

        // Фильтр и скрытые файлы: обновление по изменению текста/флажка
        filterBox.TextChanged += (_, _) =>
        {
            Resolve().FilterMask = filterBox.Text;
            _vm.UpdateAll();
        };
        hidden.IsCheckedChanged += (_, _) =>
        {
            Resolve().ShowHidden = hidden.IsChecked == true;
            _vm.UpdateAll();
        };

        // Двойной клик — открыть/перейти в каталог
        list.DoubleTapped += (_, _) => OpenFromUi(list);

        // Перетаскивание элементов между панелями (стиль TC/MC)
        list.PointerMoved += OnListPointerMoved;
        list.PointerReleased += OnListPointerReleased;
        // Любое изменение выделения в UI (клик, стрелки, Ctrl+клик) копируется
        // в модель панели — иначе ViewCommand/F3 видит пустое SelectedPaths
        list.SelectionChanged += (_, _) => OnListSelectionChanged(list);
        if (!_allowDropLists.Contains(list))
        {
            _allowDropLists.Add(list);
            DragDrop.AddDropHandler(list, OnPanelDragDrop);
            DragDrop.SetAllowDrop(list, true); // панель принимает перенос
        }
        // Активная панель — та, куда пользователь кликнул или где фокус
        // (иначе F5/F6/Ctrl+C/V работают всегда в левую панель — баг)
        list.GotFocus += (_, _) => SetActivePanel(list);
        pathBox.GotFocus += (_, _) => SetActivePanel(list);
        filterBox.GotFocus += (_, _) => SetActivePanel(list);
        hidden.IsCheckedChanged += (_, _) => { if (!_guardUiEvents) SetActivePanel(list); };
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
        if ((list.SelectedItem as RowModel)?.Entry is not FileEntry entry) return;
        _vm.OpenEntry(entry);
        SyncSelectionFromUi();
    }

    // ===================== Курсор и выделение =====================

    /// <summary>Обработка клавиш на списке: Enter, Space, быстрый фильтр.</summary>
    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not ListBox list) return;
        var panel = ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;

        // Enter — открыть выбранный элемент
        if (e.Key is Key.Enter or Key.Return)
        {
            if ((list.SelectedItem as RowModel)?.Entry is FileEntry entry)
            {
                _vm.OpenEntry(entry);
                SyncSelectionFromUi();
            }
            e.Handled = true;
            return;
        }

        // Space — переключить выделение элемента (как в TC, без перехода вниз)
        if (e.Key == Key.Space && (list.SelectedItem as RowModel) is { Entry: { } item } && !item.IsParent)
        {
            ExtendedSelection.Toggle(panel.Model.SelectedPaths, item.FullPath);
            _selectAnchor = item.FullPath; // якорь для Shift+стрелок (PNL-10)
            SyncSelectionFromUi();
            e.Handled = true;
            return;
        }

        // Shift+стрелки — расширение выделения от якоря (PNL-10)
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && e.Key is Key.Up or Key.Down)
        {
            var paths = panel.Model.Entries.Select(en => en.FullPath).ToList();
            if (paths.Count > 0 && (list.SelectedItem as RowModel)?.Entry is { } cur)
            {
                if (_selectAnchor is null) _selectAnchor = cur.FullPath;
                var anchorIdx = ExtendedSelection.AnchorIndex(paths, _selectAnchor);
                if (anchorIdx < 0) anchorIdx = ExtendedSelection.AnchorIndex(paths, cur.FullPath);
                // Граница текущего выделения: для вниз — самый нижний, для вверх — самый верхний
                var edge = e.Key == Key.Down
                    ? MaxSelectedIndex(list.Selection, paths.Count)
                    : MinSelectedIndex(list.Selection, paths.Count);
                if (edge < 0) edge = anchorIdx;
                var target = e.Key == Key.Down
                    ? Math.Min(edge + 1, paths.Count - 1)
                    : Math.Max(edge - 1, 0);
                if (anchorIdx >= 0)
                {
                    ApplyRangeSelection(list, anchorIdx, target, paths.Count);
                    SyncSelectionFromUi();
                    _vm.UpdateAll();
                }
            }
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

    /// <summary>
    /// Изменение выделения списка панели: синхронизируем UI -> модель и
    /// обновляем статус/быстрый просмотр. Работает для клика, стрелок и
    /// Ctrl+клика — встроенный выбор ListBox применяется после PointerPressed.
    /// </summary>
    private void OnListSelectionChanged(ListBox list)
    {
        if (_guardUiEvents) return; // программные изменения не трогают модель
        var panel = ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;
        SyncSelectionFromUi(panel);
        _vm.UpdateAll();
    }

    /// <summary>Копирует выделение UI в модель активной панели.</summary>
    private void SyncSelectionFromUi()
        => SyncSelectionFromUi(_lastPressedPanel ?? _vm.Active);

    /// <summary>Копирует выделение UI в модель указанной панели.</summary>
    private void SyncSelectionFromUi(PanelViewModel panel)
    {
        var list = ReferenceEquals(panel, _vm.Left) ? LeftList : RightList;

        // Синхронизируем выделение: UI -> модель
        panel.Model.SelectedPaths.Clear();
        if (list.SelectedItems is { } sel)
            foreach (var item in sel.OfType<RowModel>())
                panel.Model.SelectedPaths.Add(item.Entry.FullPath);
        UpdateQuickView();
        UpdateInfoPanel();
    }

    // ============================ Быстрый просмотр (PNL-01, Ctrl+Q) ============================

    /// <summary>Показать/скрыть панель быстрого просмотра под панелями.</summary>
    private void ToggleQuickView()
    {
        QuickViewPanel.IsVisible = !QuickViewPanel.IsVisible;
        if (QuickViewPanel.IsVisible) UpdateQuickView();
    }

    /// <summary>Обновить quick view по выделению активной панели (текст/hex/каталог).</summary>
    private void UpdateQuickView()
    {
        if (!QuickViewPanel.IsVisible) return;
        var model = _vm.Active.Model;
        var selected = model.Entries.FirstOrDefault(e => model.SelectedPaths.Contains(e.FullPath) && !e.IsParent);
        QuickViewText.Text = selected is null
            ? "(нет выделения)"
            : new QuickPreviewService(model.FileSystem).BuildPreview(selected);
    }

    // ============================ Информационная панель (PNL-02, Ctrl+L) ============================

    /// <summary>Показать/скрыть информационную панель над quick view.</summary>
    private void ToggleInfoPanel()
    {
        InfoPanelText.IsVisible = !InfoPanelText.IsVisible;
        if (InfoPanelText.IsVisible) UpdateInfoPanel();
    }

    /// <summary>Обновить сводку активной панели (элементы, размер, выделение, диск).</summary>
    private void UpdateInfoPanel()
    {
        if (!InfoPanelText.IsVisible) return;
        var model = _vm.Active.Model;
        InfoPanelText.Text = InfoPanelService.BuildSummary(model.FileSystem, model.CurrentPath, model.Entries, model.SelectedPaths);
    }

    /// <summary>Самый нижний выбранный индекс списка (-1 если пусто).</summary>
    private static int MaxSelectedIndex(ISelectionModel selection, int count)
    {
        for (var i = count - 1; i >= 0; i--)
            if (selection.IsSelected(i))
                return i;
        return -1;
    }

    /// <summary>Самый верхний выбранный индекс списка (-1 если пусто).</summary>
    private static int MinSelectedIndex(ISelectionModel selection, int count)
    {
        for (var i = 0; i < count; i++)
            if (selection.IsSelected(i))
                return i;
        return -1;
    }

    /// <summary>После навигации синхронизирует поля ввода панелей.</summary>
    private void SyncUiInputs()
    {
        // Программная установка значений не должна менять активную панель
        _guardUiEvents = true;
        try
        {
            LeftPathBox.Text = _vm.Left.CurrentPath;
            RightPathBox.Text = _vm.Right.CurrentPath;
            LeftFilterBox.Text = _vm.Left.FilterMask ?? "";
            RightFilterBox.Text = _vm.Right.FilterMask ?? "";
            LeftHiddenCheck.IsChecked = _vm.Left.ShowHidden;
            RightHiddenCheck.IsChecked = _vm.Right.ShowHidden;
        }
        finally
        {
            _guardUiEvents = false;
        }
    }

    /// <summary>Копирует выделение модели в список UI.</summary>
    private void SyncUiSelectionSetter()
    {
        // Выбор отображается через ListBox.SelectedItems — здесь можно расширить при необходимости
    }

    // ===================== Заголовки сортировки =====================

    /// <summary>Клик по заголовку колонки: сортировка панели по столбцу.</summary>
    private void OnSortHeaderClicked(ColumnKind kind, PanelViewModel panel, PointerPressedEventArgs e)
    {
        var column = SortColumnFor(kind);
        if (panel.SortColumn == column)
            panel.SortDirection = panel.SortDirection == SortDirection.Ascending
                ? SortDirection.Descending : SortDirection.Ascending;
        else
        {
            panel.SortColumn = column;
            panel.SortDirection = SortDirection.Ascending;
        }
        _vm.UpdateAll();
        BuildPanelColumns(); // перерисовываем жирность заголовков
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

    /// <summary>
    /// Свойства выделенного элемента (Alt+Enter): для единственного —
    /// карточка элемента; для нескольких — сводка по выделению (META-04).
    /// </summary>
    private void ShowActiveProperties()
    {
        var selected = _vm.Active.Model.Entries
            .Where(x => _vm.Active.Model.SelectedPaths.Contains(x.FullPath))
            .ToList();
        if (selected.Count == 0)
        {
            _vm.Active.StatusText = "Выделите элемент для просмотра свойств";
            return;
        }
        if (selected.Count == 1)
        {
            UiHelpers.ShowProperties(selected[0]);
            return;
        }

        // Множественное выделение — сводка по выделению (META-04)
        UiHelpers.ShowSelectionSummary(selected, _vm.Active.FileSystem, _vm.Active.Model.CurrentPath);
    }

    // ===================== Drag&drop (межпанельное перетаскивание) =====================

    /// <summary>
    /// Начало перетаскивания: запоминаем панель-источник и выделенное;
    /// модификаторы (Ctrl/Shift) фиксируются нажатием кнопки мыши.
    /// </summary>
    private void OnListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list) return;

        // Клик делает панель активной до синхронизации выделения
        SetActivePanel(list);
        SyncSelectionFromUi();
        // Открываем диалоги для активной панели
        _vm.OpenPropertiesDialog = ShowActiveProperties;

        // Кандидат перетаскивания: нажатый элемент (если по нему нажата кнопка)
        var point = e.GetCurrentPoint(list);
        _dragCandidate = point.Properties.IsLeftButtonPressed
            ? (list.SelectedItem as RowModel)?.Entry
            : null;
        _dragStart = point.Position;
        _dragPressedArgs = e; // сохраняем для запуска переноса при перемещении

        // Запоминаем источник перетаскивания (выделенные элементы панели)
        _dragSourcePanel = ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;

        // PNL-10: запоминаем зажатый Shift — обработаем в PointerReleased,
        // когда встроенный выбор списка уже применён
        _shiftPressed = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
    }



    /// <summary>
    /// Применяет выделение диапазона [from..to] к списку через ISelectionModel
    /// (индексы зажимаются в границы списка).
    /// </summary>
    private static void ApplyRangeSelection(ListBox list, int from, int to, int count)
    {
        var selection = list.Selection;
        selection.BeginBatchUpdate();
        selection.Clear();
        selection.SelectRange(
            ExtendedSelection.ClampIndex(Math.Min(from, to), count),
            ExtendedSelection.ClampIndex(Math.Max(from, to), count));
        selection.EndBatchUpdate();
    }

    /// <summary>Перемещение с зажатой кнопкой: запускаем перенос выделенных элементов.</summary>
    private void OnListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not ListBox list || _dragCandidate is null || _dragCandidate.IsParent || _dragPressedArgs is null)
            return;
        // Порог перетаскивания: движение больше 5 пикселей от точки нажатия
        var pos = e.GetPosition(list);
        if (Math.Abs(pos.X - _dragStart.X) < 5 && Math.Abs(pos.Y - _dragStart.Y) < 5) return;

        // Собираем пути: нажатый элемент + всё выделение этой же панели
        // Из архива перетаскивание запрещено (пути виртуальные)
        if (_dragSourcePanel is not null &&
            FiFM.Core.Archives.ArchivePath.IsArchive(_dragSourcePanel.CurrentPath))
            return;
        var paths = new List<string>();
        if (list.SelectedItems is { } selected)
            foreach (var item in selected)
                if (item is RowModel rm && !string.IsNullOrEmpty(rm.Entry.FullPath))
                    paths.Add(rm.Entry.FullPath);
        if (!_dragCandidate.IsParent && !paths.Contains(_dragCandidate.FullPath))
            paths.Add(_dragCandidate.FullPath);
        if (paths.Count == 0) return;

        _dragCandidate = null; // один перенос за нажатие
        // Формируем перенос данных (массив путей) и запускаем системный перенос.
        // Свой формат — для панелей FiFM; стандартные payload — для внешних
        // приложений (текст и text/uri-list, OS-02)
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(FiFMPathsFormat, paths.ToArray()));
        transfer.Add(DataTransferItem.Create(
            DataFormat.CreateStringPlatformFormat(ExternalDragData.UriListFormat),
            ExternalDragData.BuildUriList(paths)));
        transfer.Add(DataTransferItem.Create(
            DataFormat.CreateStringPlatformFormat("text/plain"),
            ExternalDragData.BuildPlainText(paths)));
        _ = DragDrop.DoDragDropAsync(_dragPressedArgs, transfer, DragDropEffects.Copy | DragDropEffects.Move);
        _dragPressedArgs = null;
    }

    /// <summary>
    /// Отпускание кнопки на списке: сбрасываем кандидата перетаскивания и
    /// обрабатываем расширенное выделение (PNL-10): без Shift якорем
    /// становится кликнутый элемент; со Shift применяется диапазон от якоря
    /// до кликнутого элемента (включительно).
    /// </summary>
    private void OnListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _dragCandidate = null;
        _dragPressedArgs = null;

        if (sender is not ListBox list) return;
        if ((list.SelectedItem as RowModel)?.Entry is not { } clicked) return;
        var panel = ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;
        var paths = panel.Model.Entries.Select(en => en.FullPath).ToList();

        // Shift+клик: диапазон от якоря до кликнутого элемента
        if (_shiftPressed && e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _selectAnchor is { } anchor)
        {
            var anchorIdx = ExtendedSelection.AnchorIndex(paths, anchor);
            var clickedIdx = ExtendedSelection.AnchorIndex(paths, clicked.FullPath);
            if (anchorIdx >= 0 && clickedIdx >= 0)
            {
                ApplyRangeSelection(list, anchorIdx, clickedIdx, paths.Count);
                SyncSelectionFromUi();
                _vm.UpdateAll();
            }
            return; // якорь при расширении не двигается
        }

        // Обычный клик: якорь = кликнутый элемент
        _selectAnchor = clicked.FullPath;
    }

    /// <summary>
    /// Приём перетаскивания в панель: валидация и копирование/перемещение
    /// элементов из другой панели (Ctrl — копировать, Shift — переместить).
    /// </summary>
    private void OnPanelDragDrop(object? sender, DragEventArgs e)
    {
        if (sender is not ListBox list) return;
        var target = ReferenceEquals(list, LeftList) ? _vm.Left : _vm.Right;
        var source = _dragSourcePanel;

        // Копирование внутри одной панели не поддерживается — отмена
        if (source is null || ReferenceEquals(source, target))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        // Извлекаем пути из переносимых данных
        string[]? paths = null;
        foreach (var item in e.DataTransfer.Items)
        {
            if (item.TryGetRaw(FiFMPathsFormat) is string[] p)
            {
                paths = p;
                break;
            }
        }
        if (paths is null || paths.Length == 0)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        // Валидация: нельзя бросать в себя/подкаталог источника
        if (!DropPolicy.CanDrop(target.CurrentPath, paths, target.FileSystem) ||
            FiFM.Core.Archives.ArchivePath.IsArchive(target.CurrentPath))
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }

        // Выбор действия: Ctrl/Shift — по модификаторам, иначе — запрос пользователя
        var action = DropPolicy.ActionFromModifiers(
            e.KeyModifiers.HasFlag(KeyModifiers.Control),
            e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        _ = HandleDropAsync(target, paths, action);
        e.DragEffects = DragDropEffects.Copy | DragDropEffects.Move;
    }

    /// <summary>Выполняет копирование/перемещение после дропа, спрашивая действие при необходимости.</summary>
    private async Task HandleDropAsync(PanelViewModel target, string[] paths, DropAction action)
    {
        if (action == DropAction.Cancel)
        {
            // Без модификаторов: спрашиваем у пользователя (стиль TC)
            var choice = await UiHelpers.ChooseCopyOrMove();
            if (choice is null) return;
            action = choice.Value;
        }

        var entries = paths.Select(ResolveEntryByPath).Where(x => x is not null).Select(x => x!).ToList();
        if (entries.Count == 0) return;

        var overwrite = await UiHelpers.ConfirmOverwrite(target.CurrentPath);

        // Прогресс на кнопке окна в панели задач (OS-03)
        var hwnd = TaskbarHwnd;
        if (hwnd != IntPtr.Zero)
            FiFM.Core.TaskbarProgress.SetProgress(hwnd, FiFM.Core.TaskbarProgress.ProgressState.Normal);

        void Report(FiFM.Core.FileOperationProgress progress)
        {
            _vm.ReportProgressPublic(progress);
            if (hwnd != IntPtr.Zero && progress.Total > 0)
                FiFM.Core.TaskbarProgress.SetProgress(hwnd, FiFM.Core.TaskbarProgress.ProgressState.Normal,
                    (ulong)progress.Processed, (ulong)progress.Total);
        }

        var result = action == DropAction.Move
            ? _vm.Operations.Move(entries, target.CurrentPath, overwrite, Report)
            : _vm.Operations.Copy(entries, target.CurrentPath, overwrite, Report);

        if (hwnd != IntPtr.Zero)
            FiFM.Core.TaskbarProgress.ClearProgress(hwnd);
        // Если окно не в фокусе — мигаем кнопкой в панели задач, чтобы привлечь внимание
        if (!IsActive && hwnd != IntPtr.Zero)
            FiFM.Core.TaskbarProgress.Flash(hwnd);

        _vm.ReportResultPublic(result);
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    /// <summary>Дескриптор окна для прогресса/мигания в панели задач (OS-03).</summary>
    private IntPtr TaskbarHwnd => TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    /// <summary>Создаёт FileEntry по пути (для приёма перетаскивания).</summary>
    private static FileEntry? ResolveEntryByPath(string path)
    {
        try
        {
            if (Directory.Exists(path))
                return new FileEntry { FullPath = path, Name = new DirectoryInfo(path).Name, IsDirectory = true };
            if (File.Exists(path))
            {
                var fi = new FileInfo(path);
                return new FileEntry
                {
                    FullPath = path,
                    Name = fi.Name,
                    Size = fi.Length,
                    Modified = fi.LastWriteTime,
                    Attributes = fi.Attributes,
                };
            }
        }
        catch (Exception) { /* недоступный путь — пропускаем */ }
        return null;
    }

    // ===================== Диалоги: столбцы и подсветка =====================

    /// <summary>Меню → Вид → Столбцы панелей…: настройка раскладки столбцов.</summary>
    private void OnColumnsDialogClicked(object? sender, RoutedEventArgs e)
    {
        var dialog = new ColumnsDialog(_vm.Left.Columns)
        {
            // После применения перестраиваем заголовки и списки
            Applied = () => { BuildPanelColumns(); _vm.RebuildPanels(); },
        };
        dialog.Show(this);
    }

    /// <summary>Меню → Вид → Подсветка имён…: редактирование правил подсветки.</summary>
    private void OnHighlightDialogClicked(object? sender, RoutedEventArgs e)
    {
        var dialog = new HighlightRulesDialog(_vm)
        {
            // После применения применяем правила к панелям
            Applied = () => { _vm.ApplyHighlightRules(_vm.Config.HighlightRules); _vm.CaptureConfig(); },
        };
        dialog.Show(this);
    }

    // ===================== Навигация и прочие обработчики =====================

    /// <summary>Обработка клавиши Tab (переключение панелей) на уровне окна.</summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        // Tab уже обработан KeyBinding; здесь можно расширить при необходимости
    }

    // ============================ Командная строка (CMD-01) ============================

    /// <summary>Диалог палитры пользовательских команд (F12, CMD-03).</summary>
    private async void ShowCommandPaletteDialog()
    {
        var dialog = new CommandPaletteDialog(_vm);
        await dialog.ShowDialog(this);
    }

    /// <summary>Открывает диалог настройки панели кнопок (CMD-04) и перестраивает панель.</summary>
    private async void OnButtonBarDialogClicked(object? sender, RoutedEventArgs e)
    {
        var dialog = new ButtonBarDialog(_vm);
        await dialog.ShowDialog(this);
        RebuildButtonBarPanel();
    }

    /// <summary>Плоский вид (PNL-03): обработчик пункта меню «Вид».</summary>
    private async void OnFlatViewDialogClicked(object? sender, RoutedEventArgs e)
    {
        var dialog = new FlatViewDialog(_vm.Active.FileSystem, _vm.Active.Model.CurrentPath);
        await dialog.ShowDialog(this);
        if (dialog.SelectedPath is { } path)
            _vm.NavigateToPath(path);
    }

    /// <summary>«Размер каталога…» (PNL-05): рекурсивный подсчёт активного каталога.</summary>
    private async void OnDirectorySizeClicked(object? sender, RoutedEventArgs e)
    {
        var fs = _vm.Active.FileSystem;
        var path = _vm.Active.Model.CurrentPath;
        _vm.Active.StatusText = $"Измеряю {path}…";
        var result = await Task.Run(() => new DirectorySizeService(fs).Measure(path));
        var lines = new List<string>
        {
            $"Каталог: {path}",
            $"Размер: {result.SizeText} ({result.TotalBytes:N0} байт)",
            $"Файлов: {result.FileCount}, каталогов: {result.DirectoryCount}",
        };
        if (result.ErrorCount > 0)
            lines.Add($"Недоступно каталогов: {result.ErrorCount}");
        await UiHelpers.AskText("Размер каталога", string.Join(Environment.NewLine, lines) + Environment.NewLine + "(закрыть — OK)");
        _vm.Active.StatusText = "Готово";
    }

    /// <summary>«Дисковый анализ…» (PNL-06): текстовая карта occupied-места активного каталога.</summary>
    private async void OnDiskUsageClicked(object? sender, RoutedEventArgs e)
    {
        var fs = _vm.Active.FileSystem;
        var path = _vm.Active.Model.CurrentPath;
        _vm.Active.StatusText = $"Анализирую {path}…";
        var root = await Task.Run(() => new DiskUsageAnalyzer(fs).Analyze(path));
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{root.Path}: {root.SizeText}");
        foreach (var child in root.Children)
        {
            var pct = child.ShareOf(root.Children) * 100;
            sb.AppendLine($"  {child.Name,-30} {child.SizeText,12}  ({pct,5:F1}%)");
            foreach (var gc in child.Children)
                sb.AppendLine($"    {gc.Name,-28} {gc.SizeText,12}");
        }
        await UiHelpers.AskText("Дисковый анализ", sb.ToString() + Environment.NewLine + "(закрыть — OK)");
        _vm.Active.StatusText = "Готово";
    }

    // ============ Синхронная навигация панелей (PNL-09) ============

    private void OnSyncNavModeClicked(object? sender, RoutedEventArgs e) { /* подменю-заголовок */ }

    private void OnSyncNavOffClicked(object? sender, RoutedEventArgs e) => SetSyncNavMode(SyncNavigation.SyncNavMode.Off, "Выключена");

    private void OnSyncNavMirrorClicked(object? sender, RoutedEventArgs e) => SetSyncNavMode(SyncNavigation.SyncNavMode.Mirror, "Зеркальная");

    private void OnSyncNavRelativeClicked(object? sender, RoutedEventArgs e) => SetSyncNavMode(SyncNavigation.SyncNavMode.Relative, "Относительная");

    // --- Язык интерфейса (UI-04) ---

    /// <summary>Сервис локализации интерфейса (UI-04).</summary>
    public static LocalizationService L10n { get; } = LocalizationService.CreateDefault();

    private void OnLanguageRuClicked(object? sender, RoutedEventArgs e) => SetUiLanguage(UiLanguage.Ru);

    private void OnLanguageEnClicked(object? sender, RoutedEventArgs e) => SetUiLanguage(UiLanguage.En);

    /// <summary>Переключает язык интерфейса и сохраняет настройку.</summary>
    private void SetUiLanguage(UiLanguage language)
    {
        L10n.SetLanguage(language);
        _vm.Config.Language = language;
        try { _vm.ConfigStore?.Save(_vm.Config); } catch (Exception) { /* не критично */ }
        LanguageMenu.Header = L10n.T("Menu.View") + " — " + (language == UiLanguage.Ru ? "Русский" : "English");
        ApplyLocalizedStatus();
    }

    /// <summary>Обновляет статусные строки панелей с учётом языка (UI-04).</summary>
    private void ApplyLocalizedStatus()
    {
        _vm.Left.StatusText = L10n.T("Status.Ready");
        _vm.Right.StatusText = L10n.T("Status.Ready");
    }

    private void SetSyncNavMode(SyncNavigation.SyncNavMode mode, string label)
    {
        _vm.Config.SyncNavMode = mode;
        _vm.Active.StatusText = $"Синхронная навигация: {label}";
    }

    /// <summary>«Метка файла…» (PNL-08): тег + рейтинг для выделенных файлов активной панели.</summary>
    private async void OnTagFileClicked(object? sender, RoutedEventArgs e)
    {
        var paths = _vm.Active.Model.Entries
            .Where(en => _vm.Active.Model.SelectedPaths.Contains(en.FullPath) && !en.IsParent)
            .Select(en => en.FullPath)
            .ToList();
        if (paths.Count == 0)
        {
            _vm.Active.StatusText = "Нет выделенных файлов";
            return;
        }

        var tags = TagService.FromJson(_vm.Config.TagsJson);
        var sample = tags.Get(paths[0]);
        var answer = await UiHelpers.AskText(
            "Метка файла",
            "Формат: теги через запятую;рейтинг (0–5). Пример: работа,срочно;3",
            sample is null ? "" : $"{string.Join(",", sample.Tags)};{sample.Rating}");
        if (answer is null) return;

        var parts = answer.Split(';', 2);
        var tagList = parts[0].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var rating = parts.Length > 1 && int.TryParse(parts[1].Trim(), out var r) ? Math.Clamp(r, 0, TagService.MaxRating) : 0;
        foreach (var path in paths)
            tags.Set(path, rating, tagList);
        _vm.Config.TagsJson = tags.ToJson();
        _vm.Active.StatusText = $"Метка установлена: {paths.Count} файл(ов)";
    }

    /// <summary>«Временная шкала…» (PNL-12): помесячная гистограмма дат модификации файлов.</summary>
    private async void OnTimelineClicked(object? sender, RoutedEventArgs e)
    {
        var fs = _vm.Active.FileSystem;
        var path = _vm.Active.Model.CurrentPath;
        _vm.Active.StatusText = $"Строю временную шкалу {path}…";
        var periods = await Task.Run(() => new TimelineService(fs).Build(path, periods: 12));
        var max = Math.Max(1, periods.Max(p => p.FileCount));
        var sb = new System.Text.StringBuilder();
        foreach (var p in periods)
        {
            var bar = new string('█', (int)Math.Round(p.FileCount * 30.0 / max));
            sb.AppendLine($"{p.Label}  {p.FileCount,5}  {bar}");
        }
        await UiHelpers.AskText("Временная шкала", sb.ToString() + Environment.NewLine + "(закрыть — OK)");
        _vm.Active.StatusText = "Готово";
    }

    // ============ Режимы отображения панели (PNL-04) ============

    private void OnViewModeMenuClicked(object? sender, RoutedEventArgs e) { /* подменю-заголовок */ }

    private void OnViewModeDetailsClicked(object? sender, RoutedEventArgs e) => SetViewMode(PanelViewModes.ViewMode.Details, "Подробно");

    private void OnViewModeCompactClicked(object? sender, RoutedEventArgs e) => SetViewMode(PanelViewModes.ViewMode.Compact, "Компактно");

    private void OnViewModeTilesClicked(object? sender, RoutedEventArgs e) => SetViewMode(PanelViewModes.ViewMode.Tiles, "Плитки");

    /// <summary>Применяет режим отображения к активной панели (PNL-04).</summary>
    private void SetViewMode(PanelViewModes.ViewMode mode, string label)
    {
        var left = ReferenceEquals(_vm.Active, _vm.Left);
        if (left) _vm.Config.Left.ViewMode = mode;
        else _vm.Config.Right.ViewMode = mode;

        // Размер шрифта списка — по режиму (базой служит изначальный размер до масштабирования).
        var list = left ? LeftList : RightList;
        if (list is not null && _baseFontSize > 0)
            list.FontSize = PanelViewModes.FontSize(mode) * _uiScale;
        _vm.Active.StatusText = $"Режим отображения: {label}";
    }

    /// <summary>«Быстрый фильтр активной панели…» (PNL-11): слова через пробел, «-слово» исключает.</summary>
    private async void OnQuickFilterClicked(object? sender, RoutedEventArgs e)
    {
        var query = await UiHelpers.AskText(
            "Быстрый фильтр",
            "Слова через пробел; «-слово» исключает. Пример: отчёт -черновик",
            _vm.Active.QuickQuery);
        if (query is null) return;
        _vm.Active.QuickQuery = query;
        _vm.Active.StatusText = QuickFilter.Describe(query);
    }

    /// <summary>«Группировка активной панели…» (PNL-14): текстовая карта групп текущего каталога.</summary>
    private async void OnGroupPanelClicked(object? sender, RoutedEventArgs e)
    {
        var panel = _vm.Active;
        var groups = await Task.Run(() => EntryGrouper.BuildGroups(panel.Model.Entries, panel.SortColumn, panel.SortDirection));
        var sb = new StringBuilder();
        sb.AppendLine(panel.CurrentPath);
        foreach (var group in groups)
        {
            sb.AppendLine();
            sb.AppendLine(group.Header);
            foreach (var entry in group.Entries)
                sb.Append("  ").AppendLine(entry.Name);
        }
        if (groups.Count == 0)
            sb.AppendLine("(каталог пуст)");
        await UiHelpers.AskText("Группировка", sb.ToString() + Environment.NewLine + "(закрыть — OK)");
        _vm.Active.StatusText = "Готово";
    }

    /// <summary>«Запомнить раскладку колонок текущей папки» (PNL-07).</summary>
    private void OnSaveColumnPresetClicked(object? sender, RoutedEventArgs e)
    {
        var panel = _vm.Active;
        if (string.IsNullOrWhiteSpace(panel.CurrentPath))
        {
            panel.StatusText = "Нет каталога для сохранения раскладки";
            return;
        }
        var store = new ColumnPresetStore();
        store.FromJson(_vm.Config.ColumnPresetsJson);
        store.Set(panel.CurrentPath, panel.Columns.Columns);
        _vm.Config.ColumnPresetsJson = store.ToJson();
        panel.StatusText = $"Раскладка колонок запомнена: {panel.CurrentPath}";
    }

    /// <summary>«Сбросить раскладку колонок текущей папки» (PNL-07).</summary>
    private void OnResetColumnPresetClicked(object? sender, RoutedEventArgs e)
    {
        var panel = _vm.Active;
        if (string.IsNullOrWhiteSpace(panel.CurrentPath))
        {
            panel.StatusText = "Нет каталога для сброса раскладки";
            return;
        }
        var store = new ColumnPresetStore();
        store.FromJson(_vm.Config.ColumnPresetsJson);
        var removed = store.Remove(panel.CurrentPath);
        _vm.Config.ColumnPresetsJson = store.ToJson();
        panel.StatusText = removed
            ? $"Раскладка колонок сброшена: {panel.CurrentPath}"
            : $"Сохранённой раскладки нет: {panel.CurrentPath}";
    }

    /// <summary>«Сводка миниатюр активной панели…» (PNL-15): сколько элементов станут миниатюрами.</summary>
    private async void OnMiniatureSummaryClicked(object? sender, RoutedEventArgs e)
    {
        var panel = _vm.Active;
        var images = panel.Model.Entries.Count(en => !en.IsParent && !en.IsDirectory && MiniatureTools.IsImage(en.Name));
        var total = panel.Model.Entries.Count(en => !en.IsParent);
        await UiHelpers.AskText("Миниатюры",
            $"{panel.CurrentPath}\nВсего элементов: {total}\nИзображений (миниатюры): {images}\nКэш миниатюр строится при показе плитки (PNL-04).");
        _vm.Active.StatusText = "Готово";
    }

    /// <summary>«Открыть с помощью…» (CMD-07): список внешних инструментов.</summary>
    private async void OnExternalToolsClicked(object? sender, RoutedEventArgs e)
    {
        var dialog = new ExternalToolsDialog(_vm);
        await dialog.ShowDialog(this);
    }

    /// <summary>«Файлы → Выполнить скрипт…» (CMD-05): выбор файла скрипта и запуск в активной панели.</summary>
    private async void OnRunScriptClicked(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите скрипт",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Скрипты FiFM") { Patterns = ["*.fifmscript", "*.txt"] },
                new FilePickerFileType("Все файлы") { Patterns = ["*"] },
            ],
        });
        if (files.Count == 0) return;

        string script;
        try
        {
            script = await System.IO.File.ReadAllTextAsync(files[0].Path.LocalPath);
        }
        catch (Exception ex)
        {
            _vm.Active.StatusText = $"Не удалось прочитать скрипт: {ex.Message}";
            return;
        }

        var engine = new FiFM.Core.ScriptEngine(_vm.Active.FileSystem);
        var result = engine.Run(script, _vm.Active.CurrentPath);

        if (!IsCommandBarVisible()) ToggleCommandBar();
        var output = new System.Text.StringBuilder();
        output.AppendLine($"> скрипт {System.IO.Path.GetFileName(files[0].Name)}: {(result.Succeeded ? "выполнен" : "ошибка")}");
        foreach (var text in result.Output) output.AppendLine(text);
        CmdOutput.Text = output.ToString();
        _vm.Active.StatusText = result.Succeeded
            ? "Скрипт выполнен"
            : $"Скрипт прерван на строке {result.ErrorLine}";
    }

    /// <summary>Видима ли в данный момент панель командной строки (CMD-01).</summary>
    private bool IsCommandBarVisible()
        => CommandBar.IsVisible && CommandBar.Height > 0;

    /// <summary>Перестраивает панель кнопок пользователя из конфигурации (CMD-04).</summary>
    private void RebuildButtonBarPanel()
    {
        if (ButtonBarPanel.Children.Count == 0 || ButtonBarPanel.Children[0] is not UserButtonBarPanel panel)
        {
            panel = new UserButtonBarPanel(_vm);
            ButtonBarPanel.Children.Clear();
            ButtonBarPanel.Children.Add(panel);
        }
        else
        {
            panel.Rebuild();
        }
    }

    /// <summary>
    /// Открывает пути из аргументов командной строки (CMD-08): первый путь —
    /// в активную панель, второй — в другую панель. Вызывается из фонового
    /// потока шлюза единственного экземпляра, поэтому маршалируется в UI.
    /// </summary>
    public void OpenPathsFromCli(IReadOnlyList<string> arguments)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var options = FiFM.Core.CliOptions.Parse(arguments);
            if (options.Paths.Count == 0) return;

            _vm.NavigateToPath(options.Paths[0]);
            if (options.Paths.Count > 1)
            {
                _vm.CursorInLeftPanel = !_vm.CursorInLeftPanel;
                _vm.NavigateToPath(options.Paths[1]);
            }
        });
    }

    /// <summary>Показать/скрыть командную строку под панелями (F11).</summary>
    private void ToggleCommandBar()
    {
        CommandBar.IsVisible = !CommandBar.IsVisible;
        if (CommandBar.IsVisible) CmdInput.Focus();
    }

    /// <summary>Enter — выполнить; стрелки вверх/вниз — история команд.</summary>
    private void OnCmdInputKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                RunCommandLine();
                e.Handled = true;
                break;
            case Key.Up:
                MoveCmdHistory(-1);
                e.Handled = true;
                break;
            case Key.Down:
                MoveCmdHistory(1);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Выполняет команду активной панели и показывает вывод под строкой ввода.</summary>
    private void RunCommandLine()
    {
        var line = CmdInput.Text?.Trim();
        if (string.IsNullOrEmpty(line)) return;

        var result = _vm.ExecuteCommand(line);

        var output = new System.Text.StringBuilder();
        output.AppendLine($"> {line}");
        foreach (var text in result.Output) output.AppendLine(text);
        if (result.ExitCode != 0) output.AppendLine($"[код возврата: {result.ExitCode}]");
        CmdOutput.Text = output.ToString();

        CmdInput.SelectAll();
        CmdInput.Focus();
    }

    /// <summary>Перемещение по истории команд (delta −1 — назад, +1 — вперёд).</summary>
    private void MoveCmdHistory(int delta)
    {
        var history = _vm.Shell.History;
        if (history.Count == 0) return;
        _cmdHistoryIndex = _cmdHistoryIndex < 0
            ? (delta < 0 ? history.Count - 1 : 0)
            : Math.Clamp(_cmdHistoryIndex + delta, 0, history.Count - 1);
        CmdInput.Text = history[_cmdHistoryIndex];
        CmdInput.CaretIndex = CmdInput.Text.Length;
    }

    private int _cmdHistoryIndex = -1;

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

    /// <summary>Диалог «Плагины…» (этап 16): список загруженных плагинов.</summary>
    private void ShowPluginsDialog()
    {
        var info = _plugins.Describe();
        if (info.Count == 0)
        {
            var closeOnly = new Button { Content = "Закрыть", IsCancel = true, MinWidth = 90 };
            var emptyPanel = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Плагины не загружены. Поместите DLL-плагин в каталог plugins/ " +
                               "рядом с FiFM.exe и перезапустите приложение.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    closeOnly,
                },
            };
            var emptyDialog = new Window
            {
                Title = "Плагины",
                Width = 440,
                Height = 240,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = emptyPanel,
            };
            closeOnly.Click += (_, _) => emptyDialog.Close();
            emptyDialog.Show(this);
            return;
        }

        // Список плагинов (PLUG-05): выбор плагина + редактирование его настроек (JSON)
        var list = new ListBox { MinWidth = 180 };
        foreach (var i in info)
            list.Items.Add($"{i.Name} {i.Version}".Trim());
        var settingsBox = new TextBox { AcceptsReturn = true, MinHeight = 140 };

        void LoadSettings(int index)
        {
            if (index >= 0 && index < info.Count)
                settingsBox.Text = FiFM.Core.PluginSettingsStore.Get(_vm.Config, info[index].Name) ?? "{}";
        }
        list.SelectionChanged += (_, e) => LoadSettings(list.SelectedIndex);
        if (list.Items.Count > 0) list.SelectedIndex = 0;

        var save = new Button { Content = "Сохранить настройку", MinWidth = 160 };
        save.Click += (_, _) =>
        {
            var index = list.SelectedIndex;
            if (index < 0 || index >= info.Count) return;
            try
            {
                FiFM.Core.PluginSettingsStore.Set(_vm.Config, info[index].Name, settingsBox.Text ?? "{}");
                _vm.Active.StatusText = $"Настройки плагина «{info[index].Name}» сохранены";
            }
            catch (ArgumentException ex)
            {
                _vm.Active.StatusText = $"Ошибка: {ex.Message}";
            }
        };

        var close = new Button { Content = "Закрыть", IsCancel = true, MinWidth = 90 };
        var install = new Button { Content = "Установить плагин…", MinWidth = 150 };
        install.Click += async (_, _) =>
        {
            // Установка плагина (PLUG-03): выбор DLL через StorageProvider, копирование в plugins/
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null) return;
            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите DLL плагина",
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType("Библиотеки DLL") { Patterns = ["*.dll"] },
                ],
            });
            var file = files.Count > 0 ? files[0] : null;
            if (file is null) return;
            try
            {
                var localPath = file.TryGetLocalPath();
                if (localPath is null)
                {
                    _vm.Active.StatusText = "Не удалось получить локальный путь к DLL";
                    return;
                }
                var catalog = new FiFM.Core.PluginCatalogService(_fs, AppContext.BaseDirectory);
                if (catalog.Install(localPath))
                {
                    _vm.Active.StatusText = $"Плагин «{Path.GetFileName(localPath)}» установлен. Перезапустите FiFM для загрузки.";
                    install.IsEnabled = false;
                }
                else
                    _vm.Active.StatusText = "Установка плагина не удалась";
            }
            catch (Exception ex)
            {
                _vm.Active.StatusText = $"Ошибка установки плагина: {ex.Message}";
            }
        };
        var panel = new DockPanel { Margin = new Thickness(16), LastChildFill = true };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Children = { install, save, close },
        };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*") };
        grid.Children.Add(list);
        settingsBox.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(settingsBox, 1);
        grid.Children.Add(settingsBox);
        panel.Children.Add(grid);

        var dialog = new Window
        {
            Title = "Плагины и настройки",
            Width = 620,
            Height = 360,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = panel,
        };
        close.Click += (_, _) => dialog.Close();
        dialog.Show(this);
    }

    /// <summary>Диалог дерева каталогов (Ctrl+B): переход в выбранный каталог.</summary>
    private async void ShowTreeDialog()
    {
        var dialog = new TreeDialog(_fs, _vm.Active.Model.CurrentPath);
        await dialog.ShowDialog(this);
        if (dialog.SelectedPath is { } path)
            _vm.NavigateToPath(path);
    }

    /// <summary>Диалог плоского вида активного каталога (PNL-03, Ctrl+Shift+B).</summary>
    private async void ShowFlatViewDialog()
    {
        var dialog = new FlatViewDialog(_vm.Active.FileSystem, _vm.Active.Model.CurrentPath);
        await dialog.ShowDialog(this);
        if (dialog.SelectedPath is { } path)
            _vm.NavigateToPath(path);
    }

    /// <summary>Диалог горячего списка (Ctrl+T): переход по выбранному каталогу.</summary>
    private async void ShowHotlistDialog()
    {
        var dialog = new HotlistDialog(_vm.Hotlist);
        await dialog.ShowDialog(this);
        if (dialog.SelectedPath is { } path)
            _vm.NavigateToPath(path);
        else
            _vm.CaptureConfig(); // сохраняем изменения hotlist (добавление/удаление)
    }

    /// <summary>Диалог синхронизации каталогов (F10): сравнение панелей и копирование.
    /// Каждая панель обслуживается своей ФС (SYNC-04: удалённые панели работают).</summary>
    private async void ShowSyncDialog()
    {
        var dialog = new SyncDialog(
            _vm.Left.FileSystem, _vm.Right.FileSystem,
            _vm.Left.Model.CurrentPath, _vm.Right.Model.CurrentPath,
            _vm.Config);
        await dialog.ShowDialog(this);
        // Сохраняем профили синхронизации (SYNC-03) в конфигурацию
        _vm.Config.SyncProfilesJson = dialog.ExportProfilesJson();
        // После синхронизации обновляем обе панели
        _vm.RefreshCommand.Execute(null);
    }

    /// <summary>Диалог сравнения файлов (Ctrl+Shift+D): выделенный файл и одноимённый в другом каталоге.</summary>
    private async void ShowDiffDialog()
    {
        var pair = _vm.GetDiffPair();
        if (pair is null)
        {
            _vm.Active.StatusText = "Выделите файл, который есть в обоих каталогах";
            return;
        }
        // ФС каждой панели: левый и правый файлы могут быть на разных ФС
        var dialog = new DiffDialog(_vm.Active.FileSystem, pair.Value.Left, _vm.Inactive.FileSystem, pair.Value.Right);
        await dialog.ShowDialog(this);
    }

    /// <summary>Просмотрщик файла (F3): вкладки текст/hex/картинка.</summary>
    private async void ShowViewerDialog(string path)
    {
        var dialog = new ViewerDialog(path, _vm.Active.FileSystem);
        await dialog.ShowDialog(this);
    }

    /// <summary>VIEW-08: последний просмотренный файл (для навигации по списку панели).</summary>
    private string? _lastViewedPath;

    /// <summary>VIEW-08: следующий файл списка активной панели в просмотрщике.</summary>
    private void OnViewerNextClicked(object? sender, RoutedEventArgs e) => OpenViewerRelative(isNext: true);

    /// <summary>VIEW-08: предыдущий файл списка активной панели в просмотрщике.</summary>
    private void OnViewerPrevClicked(object? sender, RoutedEventArgs e) => OpenViewerRelative(isNext: false);

    /// <summary>
    /// Открывает просмотрщик на следующем/предыдущем файле списка активной
    /// панели (VIEW-08): список — элементы текущей папки без «..».
    /// </summary>
    private void OpenViewerRelative(bool isNext)
    {
        var panel = _vm.Active;
        var paths = panel.Model.Entries
            .Where(en => !en.IsParent)
            .Select(en => en.FullPath)
            .ToList();
        if (paths.Count == 0)
        {
            panel.StatusText = "Список пуст — нечего просмотривать (VIEW-08)";
            return;
        }

        var current = _lastViewedPath is not null && paths.Contains(_lastViewedPath)
            ? _lastViewedPath
            : (panel.Model.SelectedPaths.Count > 0
                ? panel.Model.SelectedPaths.First()
                : paths[0]);
        var index = isNext
            ? ViewerNavigator.Next(paths, current)
            : ViewerNavigator.Previous(paths, current);
        if (index < 0)
        {
            panel.StatusText = "Файл не найден в списке (VIEW-08)";
            return;
        }

        _lastViewedPath = paths[index];
        ShowViewerDialog(_lastViewedPath);
    }

    /// <summary>Редактор файла (F4): правка текста с сохранением по Ctrl+S.</summary>
    private async void ShowEditorDialog(string path)
    {
        // ФС активной панели: редактор работает и с удалёнными панелями (FTP/SFTP)
        var dialog = new EditorDialog(_vm.Active.FileSystem, path);
        await dialog.ShowDialog(this);
        // После закрытия редактора обновляем панель (мог измениться размер файла)
        _vm.RefreshCommand.Execute(null);
    }

    /// <summary>
    /// Диалог подключения к серверу (Ctrl+F8): подключает выбранную панель
    /// к удалённой ФС (FTP/FTPS/SFTP) и перестраивает UI под новую панель.
    /// </summary>
    private async void ShowConnectDialog()
    {
        var toLeft = _vm.CursorInLeftPanel; // панель под курсором — цель подключения
        var dialog = new ConnectDialog(_vm.Config.RemoteConnections, _vm.Secrets);
        await dialog.ShowDialog(this);
        if (dialog.Connection is not { } connection) return;
        try
        {
            _vm.ConnectRemote(connection, dialog.ToLeftPanel, dialog.SavePassword);
        }
        catch (FiFM.Core.Security.HostKeyNotTrustedException hostKeyEx)
        {
            // SEC-02: ключ сервера неизвестен или не совпал — спрашиваем пользователя
            var trust = await UiHelpers.Confirm("Подлинность сервера",
                $"Ключ хоста {hostKeyEx.Host}:{hostKeyEx.Port} не подтверждён.\n\n"
                + $"Отпечаток: {hostKeyEx.Fingerprint}\n\n"
                + (_vm.HostKeys.Entries.Any(k => k.Host == hostKeyEx.Host && k.Port == hostKeyEx.Port)
                    ? "ВНИМАНИЕ: ключ отличается от сохранённого — возможна попытка перехвата (MITM).\n\n"
                    : string.Empty)
                + "Доверить ключу и подключиться?");
            if (!trust)
            {
                _vm.Active.StatusText = "Подключение отменено: ключ хоста не подтверждён.";
                return;
            }

            _vm.HostKeys.Trust(hostKeyEx.Host, hostKeyEx.Port, hostKeyEx.Fingerprint);
            try
            {
                _vm.ConnectRemote(connection, dialog.ToLeftPanel, dialog.SavePassword);
            }
            catch (Exception ex)
            {
                _vm.Active.StatusText = "Ошибка подключения: " + ex.Message;
                return;
            }
        }
        catch (Exception ex)
        {
            _vm.Active.StatusText = "Ошибка подключения: " + ex.Message;
            return;
        }

        // Панель заменена: обновляем привязки списка и полей ввода
        HookPanel(dialog.ToLeftPanel ? _vm.Left : _vm.Right,
            dialog.ToLeftPanel ? LeftList : RightList,
            dialog.ToLeftPanel ? LeftPathBox : RightPathBox,
            dialog.ToLeftPanel ? LeftFilterBox : RightFilterBox,
            dialog.ToLeftPanel ? LeftHiddenCheck : RightHiddenCheck);
        SyncUiInputs();
        _vm.UpdateAll();
        SyncSelectionFromUi();
    }

    /// <summary>
    /// Диалог прав выделенного элемента (аналог chmod в MC): работает
    /// с ФС активной панели (FTP/SFTP/in-memory); для локальной Windows
    /// ФС сообщает об отсутствии поддержки Unix-прав.
    /// </summary>
    private void ShowPermissionsDialog()
    {
        FileEntry? entry = null;
        if (_vm.Active.Model.SelectedPaths.Count == 1)
        {
            var path = _vm.Active.Model.SelectedPaths.Single();
            entry = _vm.Active.Model.Entries.FirstOrDefault(x =>
                string.Equals(x.FullPath, path, StringComparison.Ordinal));
        }
        if (entry is null)
        {
            _vm.Active.StatusText = "Выделите один элемент для изменения прав";
            return;
        }
        var dialog = new PermissionsDialog(entry, _vm.Active.FileSystem);
        dialog.Show(this);
    }

    /// <summary>
    /// Диалог контрольных сумм (этап 17): вычисление MD5/SHA1/SHA256
    /// для выделенных файлов активной панели; если выделены только
    /// каталоги — суммируются файлы внутри (рекурсивно, до 1000 шт.).
    /// </summary>
    private void ShowChecksumDialog()
    {
        var entries = _vm.Active.Model.Entries;
        var paths = _vm.Active.Model.SelectedPaths
            .Where(p => entries.FirstOrDefault(x =>
                string.Equals(x.FullPath, p, StringComparison.Ordinal)) is { IsDirectory: false })
            .ToList();
        var dialog = new ChecksumDialog(paths, _vm.Active.FileSystem);
        dialog.Show(this);
    }

    /// <summary>
    /// Диалог изменения дат (META-01): чтение/установка дат создания,
    /// доступа и записи выделенных элементов активной панели; ФС без
    /// поддержки дат (флаг FileTimes) получают сообщение об ограничении.
    /// </summary>
    private void ShowDatesDialog()
    {
        var entries = _vm.Active.Model.Entries;
        var selected = _vm.Active.Model.Entries
            .Where(x => _vm.Active.Model.SelectedPaths.Contains(x.FullPath))
            .ToList();
        if (selected.Count == 0)
        {
            _vm.Active.StatusText = "Выделите элементы для изменения дат";
            return;
        }
        var dialog = new DatesDialog(selected, _vm.Active.FileSystem);
        dialog.Show(this);
    }

    /// <summary>
    /// «Показать в проводнике» (OS-04, Ctrl+Shift+O): единственный
    /// выделенный элемент открывается файловым менеджером ОС.
    /// </summary>
    private void ShowInExplorer()
    {
        var selected = _vm.Active.Model.Entries
            .Where(x => _vm.Active.Model.SelectedPaths.Contains(x.FullPath))
            .ToList();
        if (selected.Count != 1)
        {
            _vm.Active.StatusText = "Выделите ровно один элемент для показа в проводнике";
            return;
        }

        // Локальный путь: только RealFileSystem (удалённые ФС не поддерживаются)
        var path = _vm.Active.FileSystem is RealFileSystem ? selected[0].FullPath : null;
        if (path is null)
        {
            _vm.Active.StatusText = "Показать в проводнике можно только локальные элементы";
            return;
        }

        var result = new ShowInExplorerService(new SystemProcessStarter()).Show(path);
        _vm.Active.StatusText = result.Succeeded
            ? $"Показано в проводнике: {path}"
            : $"Не удалось показать в проводнике: {string.Join("; ", result.Errors)}";
    }

    /// <summary>
    /// Диалог «Атрибуты…» (META-02): массовая установка атрибутов
    /// выделенных элементов; статус — после закрытия диалога.
    /// </summary>
    private void ShowAttributesDialog()
    {
        var selected = _vm.Active.Model.Entries
            .Where(x => _vm.Active.Model.SelectedPaths.Contains(x.FullPath))
            .ToList();
        if (selected.Count == 0)
        {
            _vm.Active.StatusText = "Выделите элементы для изменения атрибутов";
            return;
        }
        if (!AttributeService.Supports(_vm.Active.FileSystem))
        {
            _vm.Active.StatusText = "Текущая ФС не поддерживает атрибуты";
            return;
        }
        var dialog = new AttributesDialog(selected, _vm.Active.FileSystem);
        dialog.Closed += (_, _) =>
        {
            if (dialog.AppliedCount > 0)
                _vm.Active.StatusText = $"Атрибуты: обработано элементов — {dialog.AppliedCount}";
            _vm.Active.Model.Refresh();
        };
        dialog.Show(this);
    }

    /// <summary>Обработчик пункта меню «Выход» (конфигурация сохранится в Closing).</summary>
    private void OnExitClicked(object? sender, RoutedEventArgs e) => Close();

    /// <summary>
    /// Пересобрать привязки клавиш окна из реестра горячих клавиш (UI-03).
    /// Жесты разбираются KeyGesture.Parse; некорректные жесты и команды,
    /// отсутствующие в MainViewModel, пропускаются (деградация без сбоя).
    /// </summary>
    private void RebuildKeyBindings()
    {
        KeyBindings.Clear();
        foreach (var binding in _hotkeys.Current)
        {
            if (string.IsNullOrWhiteSpace(binding.Gesture))
                continue;

            // Найти команду MainViewModel по идентификатору из реестра
            var prop = CommandProperties.FirstOrDefault(
                p => string.Equals(p.Name, binding.CommandId, StringComparison.Ordinal));
            if (prop?.GetValue(_vm) is not System.Windows.Input.ICommand command)
                continue;

            KeyGesture gesture;
            try
            {
                gesture = KeyGesture.Parse(binding.Gesture);
            }
            catch (ArgumentException)
            {
                continue; // некорректный жест — пропускаем привязку
            }

            KeyBindings.Add(new KeyBinding { Gesture = gesture, Command = command });
        }
    }

    /// <summary>
    /// Диалог «Горячие клавиши…» (UI-03): переназначение жестов, конфликты,
    /// пресеты. После применения — сохранение в конфигурацию и пересборка
    /// привязок окна.
    /// </summary>
    private async void ShowHotkeysDialog()
    {
        var dialog = new HotkeysDialog(_hotkeys);
        var applied = await dialog.ShowDialog<bool>(this);
        if (applied)
        {
            // Сохранить переопределения в конфигурацию и пересобрать привязки
            _vm.Config.HotkeyOverrides = _hotkeys.ExportOverrides();
            _vm.CaptureConfig();
            RebuildKeyBindings();
        }
    }
}
