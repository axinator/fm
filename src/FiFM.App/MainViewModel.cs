using System.Windows.Input;
using FiFM.Core;

namespace FiFM.App;

/// <summary>Простая реализация ICommand для привязки команд в XAML.</summary>
public sealed class RelayCommand(Action execute, Func<bool>? canExecute = null) : ICommand
{
    /// <inheritdoc />
    public event EventHandler? CanExecuteChanged;

    /// <inheritdoc />
    public bool CanExecute(object? parameter) => canExecute?.Invoke() ?? true;

    /// <inheritdoc />
    public void Execute(object? parameter) => execute();

    /// <summary>Принудительно пересчитывает доступность команды.</summary>
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// ViewModel главного окна: две панели (<see cref="PanelViewModel"/>),
/// активная панель и все команды файлового менеджера.
/// </summary>
public sealed class MainViewModel
{
    private readonly IFileSystem _fs;
    private readonly FileOperations _ops;
    private readonly LauncherService _launcher;
    private readonly DriveService _drives;
    private readonly FiFM.Core.Archives.ArchiveService _archives = new();
    private PanelViewModel _left;
    private PanelViewModel _right;

    /// <summary>Фабрика провайдеров удалённых ФС (FTP/SFTP).</summary>
    private readonly FiFM.Core.Remote.FsProviderFactory _fsFactory = new();

    /// <summary>Горячий список каталогов (Ctrl+T, стиль MC Hotlist).</summary>
    public HotlistService Hotlist { get; } = new();

    /// <summary>
    /// Безопасное логирование (SEC-05): кольцевой in-memory буфер плюс
    /// файловый sink рядом с конфигурацией; секреты в сообщениях маскируются.
    /// </summary>
    public SafeLogger Log { get; } = new(capacity: 2000);

    /// <summary>
    /// Хранилище секретов (SEC-01): пароли удалённых подключений.
    /// На Windows — DPAPI (привязано к учётной записи), иначе — в памяти.
    /// </summary>
    public FiFM.Core.Security.ISecretStore Secrets { get; }

    /// <summary>
    /// Хранилище известных ключей хостов (SEC-02): отпечатки SFTP-серверов,
    /// которым пользователь доверил. Файл рядом с конфигурацией.
    /// </summary>
    public FiFM.Core.Security.HostKeyStore HostKeys { get; }
        = new(new RealFileSystem(),
            System.IO.Path.Combine(FiFM.Core.JsonConfigStore.ConfigDirectory, "hostkeys.json"));

    /// <summary>Набор вкладок панелей (каждая вкладка — своя пара путей).</summary>
    public TabSetModel TabSet { get; private set; } = null!;

    /// <summary>Хранилище конфигурации (null — настройки не сохраняются).</summary>
    public IConfigStore? ConfigStore { get; }

    /// <summary>Текущая конфигурация (восстанавливается при старте, сохраняется через <see cref="CaptureConfig"/>).</summary>
    public AppConfig Config { get; }
    /// <summary>Курсор мыши находится в левой или правой панели.</summary>
    public bool CursorInLeftPanel { get; set; } = true;

    /// <summary>Активная панель находится внутри архива (операции над ФС недоступны).</summary>
    private bool InArchive => FiFM.Core.Archives.ArchivePath.IsArchive(Active.Model.CurrentPath);

    /// <summary>Внутренний буфер обмена (Ctrl+C/X/V в стиле TC).</summary>
    public InternalClipboard Clipboard { get; } = new();

    /// <summary>Трекер прогресса с ETA/скоростью для фоновых переносов (OPS-08).</summary>
    private readonly ProgressTracker _progressTracker = new();

    public MainViewModel(IFileSystem fs, FileOperations ops, LauncherService launcher,
        string leftPath, string rightPath, DriveService? drives = null,
        IConfigStore? configStore = null, AppConfig? config = null,
        FiFM.Core.Security.ISecretStore? secrets = null)
    {
        _fs = fs;
        _ops = ops;
        _launcher = launcher;
        _drives = drives ?? new DriveService(new RealDriveProvider());
        ConfigStore = configStore;
        Secrets = secrets ?? FiFM.Core.Security.SecretStoreFactory.Create();
        Config = config ?? configStore?.Load() ?? new AppConfig();

        // Файловый sink лога рядом с конфигурацией (SEC-05)
        try
        {
            Log.OpenFile(System.IO.Path.Combine(FiFM.Core.JsonConfigStore.ConfigDirectory, "fifm.log"));
            Log.Info("FiFM запущен", "App");
        }
        catch (Exception ex)
        {
            // Логи не должны ронять приложение
            System.Diagnostics.Debug.WriteLine($"Лог не открыт: {ex.Message}");
        }

        // Восстанавливаем каталог панели из конфигурации, если он существует
        _left = new PanelViewModel(fs, new PanelModel(fs, ResolvePath(Config.Left.Path, leftPath), _archives));
        _right = new PanelViewModel(fs, new PanelModel(fs, ResolvePath(Config.Right.Path, rightPath), _archives));

        // Восстанавливаем сортировку и показ скрытых файлов
        _left.SortColumn = Config.Left.SortColumn;
        _left.SortDirection = Config.Left.SortDescending ? SortDirection.Descending : SortDirection.Ascending;
        _right.SortColumn = Config.Right.SortColumn;
        _right.SortDirection = Config.Right.SortDescending ? SortDirection.Descending : SortDirection.Ascending;
        if (Config.ShowHidden)
        {
            _left.ShowHidden = true;
            _right.ShowHidden = true;
        }

        // Восстанавливаем раскладку столбцов и правила подсветки из конфигурации
        if (Config.Columns.Count > 0)
        {
            foreach (var panel in new[] { _left, _right })
            {
                foreach (var c in Config.Columns)
                {
                    var col = panel.Columns.Find(c.Kind);
                    if (col is not null)
                    {
                        col.Title = c.Title;
                        col.Width = c.Width;
                        col.Visible = c.Visible;
                    }
                }
                // Приводим порядок столбцов к сохранённому (перестановка)
                for (int i = 0; i < Config.Columns.Count; i++)
                {
                    var kind = Config.Columns[i].Kind;
                    var current = panel.Columns.FindIndex(kind);
                    if (current > i) panel.Columns.Move(kind, i - current);
                }
            }
        }
        ApplyHighlightRules(Config.HighlightRules);

        // Восстанавливаем горячий список из конфигурации
        Hotlist.Load(Config.HotlistJson);

        // Восстанавливаем вкладки панелей из конфигурации
        TabSet = new TabSetModel(_left.Model, _right.Model);
        if (Config.Tabs.Count > 0)
            TabSet.RestoreTabs(Config.Tabs, Config.ActiveTabIndex);

        _left.ApplySort();
        _right.ApplySort();
    }

    /// <summary>Применяет правила подсветки к обеим панелям и перестраивает списки.</summary>
    public void ApplyHighlightRules(IReadOnlyList<HighlightRule> rules)
    {
        _left.HighlightRules = rules;
        _right.HighlightRules = rules;
        _left.Refresh();
        _right.Refresh();
    }

    /// <summary>Перестраивает списки обеих панелей (после смены раскладки/подсветки).</summary>
    public void RebuildPanels()
    {
        _left.Refresh();
        _right.Refresh();
    }

    /// <summary>Каталог из конфигурации, если он существует; иначе — запасной.</summary>
    private static string ResolvePath(string configured, string fallback) =>
        !string.IsNullOrEmpty(configured) && Directory.Exists(configured) ? configured : fallback;

    /// <summary>
    /// Зафиксировать текущее состояние панелей в <see cref="Config"/> и сохранить его.
    /// Вызывается при выходе из приложения и после применения настроек.
    /// </summary>
    public void CaptureConfig()
    {
        Config.Left.Path = _left.CurrentPath;
        Config.Right.Path = _right.CurrentPath;
        Config.Left.SortColumn = _left.SortColumn;
        Config.Left.SortDescending = _left.SortDirection == SortDirection.Descending;
        Config.Right.SortColumn = _right.SortColumn;
        Config.Right.SortDescending = _right.SortDirection == SortDirection.Descending;
        Config.ShowHidden = _left.ShowHidden;
        // Сохраняем раскладку столбцов и правила подсветки
        Config.Columns = _left.Columns.Columns.Select(c => c.Clone()).ToList();
        Config.HighlightRules = _left.HighlightRules.Select(r => r.Clone()).ToList();
        Config.HotlistJson = Hotlist.Save();
        // Сохраняем вкладки: текущее состояние — в активную вкладку
        TabSet.CaptureActive();
        Config.Tabs = TabSet.Tabs.Select(t => t.Clone()).ToList();
        Config.ActiveTabIndex = TabSet.ActiveIndex;
        ConfigStore?.Save(Config);
    }

    /// <summary>Левая панель (может быть заменена при подключении к удалённой ФС).</summary>
    public PanelViewModel Left => _left;

    /// <summary>Правая панель (может быть заменена при подключении к удалённой ФС).</summary>
    public PanelViewModel Right => _right;

    /// <summary>Активная панель (куда смотрит курсор).</summary>
    public PanelViewModel Active => CursorInLeftPanel ? _left : _right;

    /// <summary>Целевая панель для операций копирования/перемещения.</summary>
    public PanelViewModel Inactive => CursorInLeftPanel ? _right : _left;

    /// <summary>Текст строки состояния.</summary>
    public string StatusText => Active.StatusText;

    /// <summary>Список доступных дисков (для строки дисков панелей).</summary>
    public IReadOnlyList<DriveItem> Drives => _drives.GetDrives();

    /// <summary>Файловая система, используемая панелями (для диалогов поиска).</summary>
    public IFileSystem FileSystem => _fs;

    /// <summary>Операции с файлами (копирование/перемещение; для drag&drop).</summary>
    public FileOperations Operations => _ops;

    /// <summary>Показывает прогресс операции (открыт для обработчика drag&drop).</summary>
    public void ReportProgressPublic(FileOperationProgress progress) => ReportProgress(progress);

    /// <summary>Показывает результат операции в статус-баре (открыт для drag&drop).</summary>
    public void ReportResultPublic(OperationResult result) => ReportResult(result);

    /// <summary>Открыть настройки приложения (F9); устанавливается окном.</summary>
    public Action? OpenSettingsDialog { get; set; }

    /// <summary>Открыть диалог поиска (Alt+F7); устанавливается окном.</summary>
    public Action? OpenSearchDialog { get; set; }

    /// <summary>Открыть диалог поиска и замены (Ctrl+Shift+F); устанавливается окном.</summary>
    public Action? OpenSearchReplaceDialog { get; set; }

    /// <summary>Открыть диалог массового переименования (Ctrl+M); устанавливается окном.</summary>
    public Action? OpenMultiRenameDialog { get; set; }

    /// <summary>Открыть свойства выделенного элемента (Alt+Enter); устанавливается окном.</summary>
    public Action? OpenPropertiesDialog { get; set; }

    /// <summary>Открыть диалог дерева каталогов (Ctrl+B).</summary>
    public Action? OpenTreeDialog { get; set; }

    /// <summary>Открыть диалог плоского вида (PNL-03, Ctrl+Shift+B).</summary>
    public Action? OpenFlatViewDialog { get; set; }

    /// <summary>Открыть диалог горячего списка (Ctrl+T).</summary>
    public Action? OpenHotlistDialog { get; set; }

    /// <summary>Открыть диалог синхронизации каталогов (F10).</summary>
    public Action? OpenSyncDialog { get; set; }

    /// <summary>Открыть диалог сравнения файлов (Ctrl+Shift+D).</summary>
    public Action? OpenDiffDialog { get; set; }

    /// <summary>Открыть диалог контрольных сумм; устанавливается окном.</summary>
    public Action? OpenChecksumDialog { get; set; }

    /// <summary>Открыть диалог плагинов; устанавливается окном.</summary>
    public Action? OpenPluginsDialog { get; set; }

    /// <summary>Открыть просмотрщик файла (F3); устанавливается окном.</summary>
    public Action<string>? OpenViewerDialog { get; set; }

    /// <summary>Открыть редактор файла (F4); устанавливается окном.</summary>
    public Action<string>? OpenEditorDialog { get; set; }

    /// <summary>Открыть диалог подключения к серверу (Ctrl+F8); устанавливается окном.</summary>
    public Action? OpenConnectDialog { get; set; }

    /// <summary>Открыть диалог прав выделенного элемента; устанавливается окном.</summary>
    public Action? OpenPermissionsDialog { get; set; }

    /// <summary>Открыть диалог изменения дат (META-01, Ctrl+Shift+E); устанавливается окном.</summary>
    public Action? OpenDatesDialog { get; set; }

    /// <summary>Открыть диалог атрибутов (META-02).</summary>
    public Action? OpenAttributesDialog { get; set; }

    /// <summary>Показать выделенный элемент в файловом менеджере ОС (OS-04).</summary>
    public Action? OpenShowInExplorer { get; set; }

    /// <summary>Переключить командную строку под панелями (F11, CMD-01); устанавливается окном.</summary>
    public Action? ToggleCommandBar { get; set; }

    /// <summary>Переключение панели быстрого просмотра (PNL-01, Ctrl+Q).</summary>
    public Action? ToggleQuickView { get; set; }

    /// <summary>Переключение информационной панели (PNL-02, Ctrl+L).</summary>
    public Action? ToggleInfoPanel { get; set; }

    /// <summary>Открыть палитру пользовательских команд (F12, CMD-03); устанавливается окном.</summary>
    public Action? OpenCommandPaletteDialog { get; set; }

    /// <summary>Открыть редактор горячих клавиш (UI-03, Ctrl+Shift+K); устанавливается окном.</summary>
    public Action? OpenHotkeysDialog { get; set; }
    /// <summary>Оболочка командной строки (CMD-01): история команд и выполнение.</summary>
    public CommandShell Shell { get; } = new();

    // ============================ Команды ============================

    /// <summary>Перейти в родительский каталог (Backspace).</summary>
    public ICommand UpCommand => new RelayCommand(() => { Active.Model.GoUp(); UpdateAll(); });

    /// <summary>История назад (Alt+Left).</summary>
    public ICommand BackCommand => new RelayCommand(() =>
    {
        if (Active.Model.History.CanGoBack) { SafeNavigate(() => Active.Model.NavigateTo(Active.Model.History.GoBack())); UpdateAll(); }
    });

    /// <summary>История вперёд (Alt+Right).</summary>
    public ICommand ForwardCommand => new RelayCommand(() =>
    {
        if (Active.Model.History.CanGoForward) { SafeNavigate(() => Active.Model.NavigateTo(Active.Model.History.GoForward())); UpdateAll(); }
    });

    /// <summary>Обновить обе панели (Ctrl+R).</summary>
    public ICommand RefreshCommand => new RelayCommand(() => UpdateAll());

    /// <summary>Создать каталог (F7).</summary>
    public ICommand NewFolderCommand => new RelayCommand(async () =>
    {
        if (InArchive) { Active.StatusText = "Создание каталогов внутри архива недоступно"; return; }
        var name = await UiHelpers.AskText("Новый каталог", "Имя нового каталога:");
        if (string.IsNullOrWhiteSpace(name)) return;
        var result = Active.Operations.CreateDirectory(Active.CurrentPath, name);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>Создать пустой файл (Ctrl+N).</summary>
    public ICommand NewFileCommand => new RelayCommand(async () =>
    {
        if (InArchive) { Active.StatusText = "Создание файлов внутри архива недоступно"; return; }
        var name = await UiHelpers.AskText("Новый файл", "Имя нового файла:");
        if (string.IsNullOrWhiteSpace(name)) return;
        var result = Active.Operations.CreateFile(Active.CurrentPath, name);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>Переименовать выделенный элемент (F2).</summary>
    public ICommand RenameCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null) return;
        if (InArchive) { Active.StatusText = "Переименование внутри архива недоступно"; return; }
        var name = await UiHelpers.AskText("Переименование", "Новое имя:", entry.Name);
        if (string.IsNullOrWhiteSpace(name) || name == entry.Name) return;
        var result = Active.Operations.Rename(entry.FullPath, name);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>Создать ссылку на выделенный элемент (OPS-14).</summary>
    public ICommand CreateLinkCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null) return;
        if (InArchive) { Active.StatusText = "Создание ссылок внутри архива недоступно"; return; }
        if (!LinkService.IsSupported) { Active.StatusText = "Ссылки Win32 доступны только в Windows"; return; }

        var type = await UiHelpers.AskText("Создать ссылку",
            "Тип ссылки (1 — жёсткая на файл, 2 — junction, 3 — симлинк):", "3");
        if (string.IsNullOrWhiteSpace(type)) return;
        var name = await UiHelpers.AskText("Создать ссылку", "Имя ссылки:", entry.Name + " — ссылка");
        if (string.IsNullOrWhiteSpace(name)) return;

        var linkPath = Path.Combine(Active.CurrentPath, name);
        var links = new LinkService();
        try
        {
            switch (type.Trim())
            {
                case "1":
                    if (entry.IsDirectory) { Active.StatusText = "Жёсткая ссылка создаётся только для файлов"; return; }
                    links.CreateHardLink(linkPath, entry.FullPath);
                    break;
                case "2":
                    if (!entry.IsDirectory) { Active.StatusText = "Junction создаётся только для каталогов"; return; }
                    links.CreateJunction(linkPath, entry.FullPath);
                    break;
                default:
                    links.CreateSymbolicLink(linkPath, entry.FullPath, entry.IsDirectory);
                    break;
            }
            Active.StatusText = $"Ссылка создана: {name}";
        }
        catch (Exception ex)
        {
            Log.Error($"Создание ссылки не удалось: {ex}", "Links");
            Active.StatusText = $"Не удалось создать ссылку: {ex.Message}";
        }
        UpdateAll();
    });

    /// <summary>Разрезать выделенный файл на части (OPS-10).</summary>
    public ICommand SplitFileCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null) return;
        if (entry.IsDirectory) { Active.StatusText = "Разрезанию подлежат только файлы"; return; }
        if (InArchive) { Active.StatusText = "Разрезание внутри архива недоступно"; return; }

        var sizeText = await UiHelpers.AskText("Разрезать файл",
            "Размер части (МБ; по умолчанию 64):", "64");
        if (sizeText is null) return;
        long chunkSize = FiFM.Core.SplitJoinService.DefaultChunkSize;
        if (!string.IsNullOrWhiteSpace(sizeText) &&
            (!double.TryParse(sizeText.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out double mb) || mb <= 0))
        { Active.StatusText = "Некорректный размер части"; return; }
        if (double.TryParse(sizeText.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out mb) && mb > 0)
            chunkSize = (long)(mb * 1024 * 1024);

        var service = new FiFM.Core.SplitJoinService(Active.FileSystem);
        var result = service.Split(entry.FullPath, Active.CurrentPath);
        Active.StatusText = result.Succeeded
            ? $"Файл разрезан на {result.PartsCreated} частей"
            : "Разрезание не удалось: " + string.Join("; ", result.Errors);
        UpdateAll();
    });

    /// <summary>Склеить выделенные части в один файл (OPS-10).</summary>
    public ICommand JoinFileCommand => new RelayCommand(async () =>
    {
        var items = GetSelectedItems().Where(e => !e.IsDirectory).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
        if (items.Count < 2) { Active.StatusText = "Выделите две и более частей для склейки"; return; }
        if (InArchive) { Active.StatusText = "Склейка внутри архива недоступна"; return; }

        var name = await UiHelpers.AskText("Склеить файлы", "Имя итогового файла:", "joined.bin");
        if (string.IsNullOrWhiteSpace(name)) return;

        var service = new FiFM.Core.SplitJoinService(Active.FileSystem);
        var result = service.Join(items.Select(e => e.FullPath).ToList(),
            System.IO.Path.Combine(Active.CurrentPath, name), overwrite: true);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>Безопасно удалить (shred) выделенное: перезапись случайными
    /// данными перед удалением (OPS-15). Только локальные ФС.</summary>
    public ICommand ShredFileCommand => new RelayCommand(async () =>
    {
        var items = Active.Model.Entries.Where(e => Active.Model.SelectedPaths.Contains(e.FullPath)).ToList();
        if (items.Count == 0) return;
        if (InArchive) { Active.StatusText = "Shred внутри архива недоступен"; return; }

        var choice = await UiHelpers.AskText("Безопасное удаление",
            "Профиль перезаписи — 1: Fast (один проход), 2: DoD 5220.22-M (три прохода):", "1");
        if (choice is null) return;
        var profile = choice.Trim() == "2" ? ShredProfile.Dod5220_3M : ShredProfile.Fast;

        var service = new ShredService(Active.FileSystem, profile);
        int total = 0;
        var errors = new List<string>();
        try
        {
            foreach (var entry in items)
            {
                var result = entry.IsDirectory
                    ? service.ShredDirectory(entry.FullPath)
                    : service.ShredFile(entry.FullPath);
                if (result.Succeeded) total += result.ProcessedCount;
                else errors.AddRange(result.Errors);
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Shred не удалось: {ex}", "Shred");
            Active.StatusText = "Безопасное удаление не удалось: " + ex.Message;
            return;
        }

        Active.StatusText = errors.Count == 0
            ? $"Безопасно удалено: {total}"
            : "Shred завершён с ошибками: " + string.Join("; ", errors.Take(3));
        UpdateAll();
    });

    /// <summary>Тест целостности архива (ARC-06): полное чтение всех
    /// записей выделенного архива с проверкой контрольных сумм.</summary>
    public ICommand TestIntegrityCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) { Active.StatusText = "Выделите файл архива"; return; }
        if (InArchive) { Active.StatusText = "Тест целостности недоступен внутри архива"; return; }

        var service = new FiFM.Core.Archives.ArchiveIntegrityService();
        try
        {
            var result = service.Test(entry.FullPath);
            Active.StatusText = result.IsIntact
                ? $"Архив цел: проверено {result.EntriesChecked} записей, {result.BytesChecked} байт"
                : "Архив повреждён: " + string.Join("; ", result.Errors.Take(3));
        }
        catch (Exception ex)
        {
            Log.Error($"Тест целостности не удался: {ex}", "Archives");
            Active.StatusText = "Тест целостности не удалось: " + ex.Message;
        }
    });

    /// <summary>Комментарий архива (ARC-09): показать/задать комментарий ZIP.</summary>
    public ICommand ArchiveCommentCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) { Active.StatusText = "Выделите архив"; return; }
        if (InArchive) { Active.StatusText = "Комментарий недоступен внутри архива"; return; }

        try
        {
            var current = FiFM.Core.Archives.ArchiveExtrasService.GetComment(entry.FullPath);
            var comment = await UiHelpers.AskText("Комментарий архива",
                string.IsNullOrEmpty(current) ? "Текст комментария:" : "Текущий комментарий:", current);
            if (comment is null) { Active.StatusText = "Отменено"; return; }

            FiFM.Core.Archives.ArchiveExtrasService.SetComment(entry.FullPath, comment);
            Active.StatusText = string.IsNullOrEmpty(comment)
                ? "Комментарий удалён"
                : "Комментарий записан";
        }
        catch (Exception ex)
        {
            Log.Error($"Комментарий архива не установлен: {ex}", "Archives");
            Active.StatusText = "Ошибка комментария: " + ex.Message;
        }
    });

    /// <summary>Создать SFX-файл из ZIP-архива (ARC-09).</summary>
    public ICommand CreateSfxCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) { Active.StatusText = "Выделите ZIP-архив"; return; }
        if (InArchive) { Active.StatusText = "SFX недоступен внутри архива"; return; }

        try
        {
            var dest = await UiHelpers.AskText("SFX-архив", "Путь SFX-файла (.bat):",
                Path.Combine(Active.CurrentPath, Path.GetFileNameWithoutExtension(entry.FullPath) + ".bat"));
            if (string.IsNullOrWhiteSpace(dest)) { Active.StatusText = "Создание отменено"; return; }

            var run = await UiHelpers.AskText("SFX-архив", "Файл для запуска после распаковки (необязательно):", "");
            FiFM.Core.Archives.ArchiveExtrasService.CreateSfx(entry.FullPath, dest,
                runAfterExtract: string.IsNullOrWhiteSpace(run) ? null : run.Trim());
            Active.StatusText = $"SFX-файл создан: {dest}";
        }
        catch (Exception ex)
        {
            Log.Error($"SFX не создан: {ex}", "Archives");
            Active.StatusText = "Ошибка создания SFX: " + ex.Message;
        }
    });

    /// <summary>Создать многотомный ZIP-архив из выделенных (ARC-05).</summary>
    public ICommand CreateMultiVolumeArchiveCommand => new RelayCommand(async () =>
    {
        var items = GetSelectedItems();
        if (items.Count == 0) { Active.StatusText = "Нечего упаковывать"; return; }
        if (InArchive) { Active.StatusText = "Многотомный архив недоступен внутри архива"; return; }

        var sizeText = await UiHelpers.AskText("Многотомный архив", "Размер тома в МБ (например 700):", "700");
        if (!long.TryParse(sizeText?.Trim(), out var mb) || mb <= 0) { Active.StatusText = "Создание отменено"; return; }

        try
        {
            var dest = await UiHelpers.AskText("Многотомный архив", "Имя архива (.zip):",
                Path.Combine(Active.CurrentPath, "archive.zip"));
            if (string.IsNullOrWhiteSpace(dest)) { Active.StatusText = "Создание отменено"; return; }

            var service = new FiFM.Core.Archives.MultiVolumeArchiveService(
                new FiFM.Core.SplitJoinService(Active.FileSystem));
            service.Create(dest, items.Select(e => e.FullPath).ToList(), volumeSize: mb * 1024 * 1024);
            Active.StatusText = $"Многотомный архив создан: том {mb} МБ → {Path.GetFileNameWithoutExtension(dest)}.fmvol.json";
        }
        catch (Exception ex)
        {
            Log.Error($"Многотомный архив не создан: {ex}", "Archives");
            Active.StatusText = "Ошибка создания многотомного архива: " + ex.Message;
        }
    });

    /// <summary>Создать зашифрованный архив .fifa из выделенных (ARC-04).</summary>
    public ICommand CreateEncryptedArchiveCommand => new RelayCommand(async () =>
    {
        var items = GetSelectedItems();
        if (items.Count == 0) { Active.StatusText = "Нечего упаковывать"; return; }
        if (InArchive) { Active.StatusText = "Шифрование недоступно внутри архива"; return; }

        var password = await UiHelpers.AskText("Шифрованный архив", "Пароль архива (.fifa):", "");
        if (string.IsNullOrEmpty(password)) { Active.StatusText = "Создание отменено"; return; }

        try
        {
            var dest = await UiHelpers.AskText("Шифрованный архив", "Путь нового архива (.fifa):",
                Path.Combine(Active.CurrentPath, "archive.fifa"));
            if (string.IsNullOrWhiteSpace(dest)) { Active.StatusText = "Создание отменено"; return; }

            var service = new FiFM.Core.Archives.EncryptedArchiveService(Active.FileSystem);
            var count = service.Create(dest, items.Select(e => e.FullPath).ToList(), password);
            Active.StatusText = $"Зашифрованный архив создан: {count} записей → {dest}";
        }
        catch (Exception ex)
        {
            Log.Error($"Шифрованный архив не создан: {ex}", "Archives");
            Active.StatusText = "Ошибка шифрования: " + ex.Message;
        }
    });

    /// <summary>Извлечь зашифрованный архив .fifa (ARC-04).</summary>
    public ICommand ExtractEncryptedArchiveCommand => new RelayCommand(async () =>
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) { Active.StatusText = "Выделите файл архива .fifa"; return; }

        var password = await UiHelpers.AskText("Извлечение архива", "Пароль архива:", "");
        if (password is null) { Active.StatusText = "Извлечение отменено"; return; }

        try
        {
            var dest = await UiHelpers.AskText("Извлечение архива", "Каталог назначения:",
                Path.Combine(Active.CurrentPath, Path.GetFileNameWithoutExtension(entry.Name)));
            if (string.IsNullOrWhiteSpace(dest)) { Active.StatusText = "Извлечение отменено"; return; }

            var service = new FiFM.Core.Archives.EncryptedArchiveService(Active.FileSystem);
            var count = service.Extract(entry.FullPath, dest, password);
            Active.StatusText = $"Извлечено записей: {count} → {dest}";
        }
        catch (Exception ex)
        {
            Log.Error($"Извлечение архива не удалось: {ex}", "Archives");
            Active.StatusText = "Ошибка извлечения: " + ex.Message;
        }
    });

    /// <summary>Удалить выделенное (F8); подтверждение — по настройке ConfirmDelete;
    /// в корзину — по настройке UseRecycleBin (OPS-04, только локальные ФС).</summary>
    public ICommand DeleteCommand => new RelayCommand(async () =>
    {
        var items = Active.Model.Entries.Where(e => Active.Model.SelectedPaths.Contains(e.FullPath)).ToList();
        if (items.Count == 0) return;

        // ARC-02: внутри ZIP-архива удаление означает удаление записи из архива
        if (InArchive)
        {
            await DeleteFromArchiveAsync(items);
            return;
        }

        // Корзина доступна только для локальных ФС (не POSIX-панели FTP/SFTP)
        bool toTrash = Config.UseRecycleBin && !Active.FileSystem.SupportsPosixPaths;
        if (Config.ConfirmDelete)
        {
            // SEC-03: каталоги в выделении — отдельное предупреждение о содержимом
            var question = DangerConfirmations.DeleteQuestion(
                items.Count, toTrash, items.Any(e => e.IsDirectory));
            var confirm = await UiHelpers.Confirm("Подтверждение удаления", question);
            if (!confirm) return;
        }
        var result = Active.Operations.Delete(items, toTrash);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>
    /// ARC-02: удаляет выбранные записи из ZIP-архива, открытого как панель
    /// (архивные пути имеют вид «zip:путь/запись» — имя записи отрезается).
    /// Для форматов без поддержки модификации сообщает о недоступности.
    /// </summary>
    private async Task DeleteFromArchiveAsync(List<FileEntry> items)
    {
        var archivePath = Active.Model.CurrentPath;
        var archiveFile = FiFM.Core.Archives.ArchivePath.GetArchiveFile(archivePath)!;
        if (!string.Equals(_archives.GetFormat(archiveFile), FiFM.Core.Archives.ArchivePath.ZipScheme,
                StringComparison.OrdinalIgnoreCase))
        {
            Active.StatusText = "Удаление записей поддерживается только для ZIP-архивов";
            return;
        }

        var question = items.Count == 1
            ? $"Удалить запись «{items[0].Name}» из архива?"
            : $"Удалить записей из архива: {items.Count}?";
        if (!await UiHelpers.Confirm("Удаление из архива", question)) return;

        try
        {
            var names = items
                .Select(e => e.FullPath[(archivePath.Length + 1)..])
                .ToList();
            var removed = FiFM.Core.Archives.ArchiveCreator.RemoveFromZip(archiveFile, names);
            Active.StatusText = $"Удалено записей из архива: {removed}";
        }
        catch (Exception ex)
        {
            Active.StatusText = "Ошибка удаления из архива: " + ex.Message;
        }
        UpdateAll();
    }

    /// <summary>Упаковать выделенное в ZIP-архив (Ctrl+P, ARC-01/ARC-02).</summary>
    public ICommand PackCommand => new RelayCommand(async () =>
    {
        var items = Active.Model.Entries
            .Where(e => Active.Model.SelectedPaths.Contains(e.FullPath) && !e.IsParent)
            .Select(e => e.FullPath).ToList();
        if (items.Count == 0) { Active.StatusText = "Упаковка: ничего не выделено"; return; }
        if (InArchive) { Active.StatusText = "Упаковка внутри архива недоступна"; return; }

        var name = await UiHelpers.AskText("Упаковка в ZIP", "Имя архива:", "archive.zip");
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name += ".zip";
        var target = System.IO.Path.Combine(Active.CurrentPath, name);

        try
        {
            int count;
            if (System.IO.File.Exists(target))
            {
                // ARC-02: существующий архив — предложение добавить в него
                var add = await UiHelpers.Confirm("Архив уже существует",
                    $"«{name}» уже существует.\nДобавить выделенное в этот архив?");
                if (!add) return;
                count = FiFM.Core.Archives.ArchiveCreator.AddToZip(target, items);
            }
            else
            {
                count = FiFM.Core.Archives.ArchiveCreator.CreateZip(target, items);
            }
            Active.StatusText = $"Упаковано записей: {count} → {System.IO.Path.GetFileName(target)}";
        }
        catch (Exception ex)
        {
            Active.StatusText = "Ошибка упаковки: " + ex.Message;
        }
        UpdateAll();
    });

    /// <summary>Копировать из активной панели в панель под курсором (F5).</summary>
    public ICommand CopyCommand => new RelayCommand(async () =>
    {
        var items = GetSelectedItems();
        if (items.Count == 0) return;
        var (rule, renameMap, filtered) = await ResolveConflictsAsync(items);
        if (rule is null) return; // пользователь отменил
        if (filtered.Count == 0) { Active.StatusText = "Все элементы пропущены"; return; }
        var overwrite = rule == ConflictRule.Overwrite;
        // Поддержка разных ФС панелей (локальная ↔ удалённая)
        var result = CopyOrMovePanelItems(false, filtered, Active, Inactive, overwrite, ReportProgress, renameMap);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>Переместить из активной панели в панель под курсором (F6).</summary>
    public ICommand MoveCommand => new RelayCommand(async () =>
    {
        var items = GetSelectedItems();
        if (items.Count == 0) return;
        var (rule, renameMap, filtered) = await ResolveConflictsAsync(items);
        if (rule is null) return; // пользователь отменил
        if (filtered.Count == 0) { Active.StatusText = "Все элементы пропущены"; return; }
        var overwrite = rule == ConflictRule.Overwrite;
        var result = CopyOrMovePanelItems(true, filtered, Active, Inactive, overwrite, ReportProgress, renameMap);
        ReportResult(result);
        UpdateAll();
    });

    /// <summary>
    /// Запоминает правило разрешения конфликтов (OPS-03) и выбор
    /// «применить ко всем» до конца сеанса.
    /// </summary>
    private ConflictRule? _conflictRule;
    private bool _applyConflictsToAll;

    /// <summary>
    /// Разрешение конфликтов имён (OPS-03): при наличии конфликтов показывает
    /// диалог (или применяет запомненное правило); возвращает правило,
    /// карту переименований и отфильтрованный список элементов.
    /// </summary>
    private async Task<(ConflictRule? Rule, IReadOnlyDictionary<string, string>? RenameMap, IReadOnlyList<FileEntry> Items)>
        ResolveConflictsAsync(IReadOnlyList<FileEntry> items)
    {
        // Запомненное правило («применить ко всем») — без повторного диалога
        if (_applyConflictsToAll && _conflictRule is { } remembered)
        {
            var res = ConflictPolicy.Resolve(items, Inactive.CurrentPath, Inactive.FileSystem, remembered);
            return (remembered, res.RenameMap, res.Items);
        }

        var conflicts = ConflictPolicy.ConflictingNames(items, Inactive.CurrentPath, Inactive.FileSystem);
        if (conflicts.Count == 0)
            return (ConflictRule.Overwrite, null, items); // конфликтов нет — работаем как обычно

        var choice = await ConflictDialog.Show(conflicts);
        if (choice is null) return (null, null, items); // отмена
        if (choice.Value.ApplyToAll)
        {
            _conflictRule = choice.Value.Rule;
            _applyConflictsToAll = true;
        }
        var resolution = ConflictPolicy.Resolve(items, Inactive.CurrentPath, Inactive.FileSystem, choice.Value.Rule);
        return (choice.Value.Rule, resolution.RenameMap, resolution.Items);
    }

    /// <summary>Открыть субшелл (системный терминал) в активном каталоге (Ctrl+O, CMD-02).</summary>
    public ICommand TerminalCommand => new RelayCommand(() => _launcher.OpenTerminal(Active.CurrentPath));

    /// <summary>Просмотр файла (F3): внутренний просмотрщик с вкладками.</summary>
    public ICommand ViewCommand => new RelayCommand(() =>
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) return;
        OpenViewerDialog?.Invoke(entry.FullPath);
    });

    /// <summary>Редактировать файл (F4): внутренний редактор с Ctrl+S.</summary>
    public ICommand EditCommand => new RelayCommand(() =>
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) return;
        OpenEditorDialog?.Invoke(entry.FullPath);
    });

    /// <summary>Свойства выделенного элемента (Alt+Enter).</summary>
    public ICommand PropertiesCommand => new RelayCommand(() => OpenPropertiesDialog?.Invoke());

    /// <summary>Поиск файлов (Alt+F7).</summary>
    public ICommand SearchCommand => new RelayCommand(() => OpenSearchDialog?.Invoke());

    /// <summary>Поиск и замена в файлах (Ctrl+Shift+F).</summary>
    public ICommand SearchReplaceCommand => new RelayCommand(() => OpenSearchReplaceDialog?.Invoke());

    /// <summary>Массовое переименование (Ctrl+M).</summary>
    public ICommand MultiRenameCommand => new RelayCommand(() => OpenMultiRenameDialog?.Invoke());

    /// <summary>Настройки приложения (F9).</summary>
    public ICommand SettingsCommand => new RelayCommand(() => OpenSettingsDialog?.Invoke());

    /// <summary>Дерево каталогов (Ctrl+B).</summary>
    public ICommand TreeCommand => new RelayCommand(() => OpenTreeDialog?.Invoke());

    /// <summary>Плоский вид каталога (PNL-03, Ctrl+Shift+B).</summary>
    public ICommand FlatViewCommand => new RelayCommand(() => OpenFlatViewDialog?.Invoke());

    /// <summary>Горячий список (Ctrl+T).</summary>
    public ICommand HotlistCommand => new RelayCommand(() => OpenHotlistDialog?.Invoke());

    /// <summary>Синхронизация каталогов (F10).</summary>
    public ICommand SyncCommand => new RelayCommand(() => OpenSyncDialog?.Invoke());

    /// <summary>Сравнение файлов (Ctrl+Shift+D).</summary>
    public ICommand DiffCommand => new RelayCommand(() => OpenDiffDialog?.Invoke());

    /// <summary>Контрольные суммы выделенных файлов (этап 17).</summary>
    public ICommand ChecksumCommand => new RelayCommand(() => OpenChecksumDialog?.Invoke());

    /// <summary>Плагины (этап 16): список загруженных плагинов.</summary>
    public ICommand PluginsCommand => new RelayCommand(() => OpenPluginsDialog?.Invoke());

    /// <summary>Подключиться к серверу (Ctrl+F8): диалог подключения к удалённой ФС.</summary>
    public ICommand ConnectCommand => new RelayCommand(() => OpenConnectDialog?.Invoke());

    /// <summary>Права выделенного элемента (аналог chmod, этап 14).</summary>
    public ICommand PermissionsCommand => new RelayCommand(() => OpenPermissionsDialog?.Invoke());

    /// <summary>Изменение дат выделенных элементов (META-01, Ctrl+Shift+E).</summary>
    public ICommand DatesCommand => new RelayCommand(() => OpenDatesDialog?.Invoke());

    /// <summary>Атрибуты выделенных элементов (META-02, Ctrl+Shift+T).</summary>
    public ICommand AttributesCommand => new RelayCommand(() => OpenAttributesDialog?.Invoke());

    /// <summary>Показать выделенный элемент в файловом менеджере ОС (OS-04, Ctrl+Shift+O).</summary>
    public ICommand ShowInExplorerCommand => new RelayCommand(() => OpenShowInExplorer?.Invoke());

    /// <summary>Показать/скрыть командную строку под панелями (F11, CMD-01).</summary>
    public ICommand ToggleCommandBarCommand => new RelayCommand(() => ToggleCommandBar?.Invoke());

    /// <summary>Показать/скрыть панель быстрого просмотра (PNL-01, Ctrl+Q).</summary>
    public ICommand ToggleQuickViewCommand => new RelayCommand(() => ToggleQuickView?.Invoke());

    /// <summary>Показать/скрыть информационную панель (PNL-02, Ctrl+L).</summary>
    public ICommand ToggleInfoPanelCommand => new RelayCommand(() => ToggleInfoPanel?.Invoke());

    /// <summary>Открыть палитру пользовательских команд (F12, CMD-03).</summary>
    public ICommand OpenCommandPaletteCommand => new RelayCommand(() => OpenCommandPaletteDialog?.Invoke());

    /// <summary>Редактор горячих клавиш и пресеты (UI-03, Ctrl+Shift+K).</summary>
    public ICommand HotkeysCommand => new RelayCommand(() => OpenHotkeysDialog?.Invoke());

    /// <summary>
    /// Контекст активной панели для плейсхолдеров команд (CMD-06):
    /// текущий каталог и полный путь выбранного файла (null, если не выбрано).
    /// </summary>
    public (string Directory, string? SelectedFile) CommandContext()
    {
        var model = Active.Model;
        var selected = model.Entries.FirstOrDefault(e => model.SelectedPaths.Contains(e.FullPath));
        return (model.CurrentPath, selected?.FullPath);
    }

    /// <summary>
    /// Выполняет строку командной строки (CMD-01) для активной панели:
    /// cd меняет каталог панели, внешние команды выполняются в его текущем каталоге.
    /// </summary>
    public CommandResult ExecuteCommand(string line)
    {
        var model = Active.Model;
        var result = Shell.Execute(line, model.CurrentPath, model.FileSystem);
        if (result.DirectoryChanged)
        {
            model.NavigateTo(result.NewDirectory!);
            UpdateAll();
        }
        return result;
    }

    /// <summary>
    /// Подключает панель к удалённой файловой системе (FTP/FTPS/SFTP).
    /// Создаёт новую файловую систему и заменяет модель указанной панели,
    /// переносит параметры отображения (скрытые файлы, фильтр) и сохраняет
    /// параметры подключения (без пароля) в конфигурацию.
    /// </summary>
    /// <exception cref="Exception">Ошибка соединения — пробрасывается для отображения в диалоге.</exception>
    public void ConnectRemote(FiFM.Core.Remote.FsConnection connection, bool toLeft, bool savePassword = false)
    {
        // SEC-02: подставляем хранилище ключей хостов, если диалог его не задал
        if (connection.HostKeys is null)
            connection = connection with { HostKeys = HostKeys };

        var remoteFs = _fsFactory.Connect(connection);

        // Параметры отображения текущей панели переносим на новую
        var old = toLeft ? _left : _right;
        var model = new PanelModel(remoteFs, connection.RemotePath, _archives);
        model.ShowHidden = old.ShowHidden;
        model.FilterMask = old.FilterMask;

        if (toLeft) _left = new PanelViewModel(remoteFs, model);
        else _right = new PanelViewModel(remoteFs, model);
        TabSet.SwapPanel(model, toLeft);

        // Запоминаем подключение (без пароля) для быстрого повторного входа
        var cfg = new RemoteFsConfig
        {
            Protocol = connection.Protocol,
            Host = connection.Host,
            Port = connection.Port,
            Path = connection.RemotePath,
            User = connection.User,
        };
        Config.RemoteConnections.RemoveAll(r =>
            r.Host == cfg.Host && r.Protocol == cfg.Protocol && r.User == cfg.User);
        Config.RemoteConnections.Add(cfg);
        ConfigStore?.Save(Config);

        // SEC-01: пароль — в защищённое хранилище (только по запросу пользователя)
        var secretKey = FiFM.Core.Security.SecretKey.For(connection);
        if (savePassword && connection.Password.Length > 0)
            Secrets.Set(secretKey, connection.Password);
        else
            Secrets.Delete(secretKey);

        (toLeft ? _left : _right).StatusText =
            $"Подключено: {connection.Protocol}://{connection.Host}";
    }

    /// <summary>
    /// Копирование/перемещение с учётом того, используют ли панели одну ФС.
    /// При разных ФС (локальная ↔ удалённая) — поэлементный перенос через
    /// обе файловые системы; иначе — обычные операции (<see cref="FileOperations"/>).
    /// </summary>
    public OperationResult CopyOrMovePanelItems(bool move,
        IReadOnlyList<FileEntry> items, PanelViewModel source, PanelViewModel target,
        bool overwrite, Action<FileOperationProgress>? progress = null,
        IReadOnlyDictionary<string, string>? renameMap = null)
    {
        var sourceFs = source.Model.FileSystem;
        var targetFs = target.Model.FileSystem;
        if (ReferenceEquals(sourceFs, targetFs))
            return move
                ? _ops.Move(items, target.CurrentPath, overwrite, progress, renameMap)
                : _ops.Copy(items, target.CurrentPath, overwrite, progress, renameMap);
        // Кросс-ФС перенос: sourceFs читает, targetFs пишет.
        // OPS-08: точный прогресс — скорость и ETA по байтам
        var totalBytes = items.Where(i => !i.IsDirectory).Sum(i => i.Size);
        var hasDirectories = items.Any(i => i.IsDirectory);
        _progressTracker.Begin(hasDirectories ? 0 : totalBytes);
        var result = _ops.TransferCross(items, sourceFs, targetFs, target.CurrentPath, overwrite,
            deleteSource: move, progress, ReportByteProgress, renameMap);
        _progressTracker.Reset();
        return result;
    }

    /// <summary>
    /// Отчёт побайтового прогресса (OPS-08): обновляет статус активной панели
    /// скоростью и ETA. Вызывается из фонового потока переноса.
    /// </summary>
    private void ReportByteProgress(OperationProgress progress)
    {
        _progressTracker.Report(progress.Processed, progress.CurrentName,
            currentFileProcessed: progress.Processed, currentFileTotal: progress.Total);
        var snap = _progressTracker.Snapshot();
        var text = $"{snap.CurrentName}: {FileEntry.FormatSize(snap.ProcessedBytes)}";
        if (snap.BytesPerSecond > 0)
            text += $" — {FileEntry.FormatSize((long)snap.BytesPerSecond)}/с";
        if (snap.Eta is { } eta)
            text += $", ETA {eta:mm\\:ss}";
        Active.StatusText = text;
    }

    /// <summary>
    /// Возвращает пару путей для сравнения: выделенный файл и одноимённый файл
    /// в другом каталоге. Null, если выделен не файл или одноимённого нет.
    /// </summary>
    public (string Left, string Right)? GetDiffPair()
    {
        var entry = GetSingleSelected();
        if (entry is null || entry.IsDirectory) return null;
        var otherDir = Inactive.CurrentPath;
        var otherPath = Path.Combine(otherDir, entry.Name);
        // Проверка через ФС неактивной панели (может быть FTP/SFTP, а не локальный диск)
        if (!Inactive.FileSystem.Exists(otherPath)) return null;
        return (entry.FullPath, otherPath);
    }

    /// <summary>Добавить текущий каталог активной панели в hotlist.</summary>
    public ICommand AddToHotlistCommand => new RelayCommand(() =>
    {
        var path = Active.Model.CurrentPath;
        if (FiFM.Core.Archives.ArchivePath.IsArchive(path))
        {
            Active.StatusText = "Архивы нельзя добавить в hotlist";
            return;
        }
        if (Hotlist.Add(path))
            Active.StatusText = $"Добавлено в hotlist: {path}";
        else
            Active.StatusText = "Каталог уже в hotlist";
    });

    /// <summary>Переход активной панели в указанный каталог (из дерева/hotlist).</summary>
    public void NavigateToPath(string path)
    {
        try
        {
            var oldPath = Active.Model.CurrentPath;
            Active.Model.NavigateTo(path);
            ApplySyncNavigation(oldPath, path);
            UpdateAll();
        }
        catch (DirectoryNotFoundException)
        {
            Active.StatusText = $"Каталог не найден: {path}";
        }
    }

    /// <summary>Повторяет переход на второй панели согласно <see cref="AppConfig.SyncNavMode"/> (PNL-09).</summary>
    private void ApplySyncNavigation(string oldPath, string newPath)
    {
        if (Config.SyncNavMode == SyncNavigation.SyncNavMode.Off) return;
        var other = ReferenceEquals(Active, _left) ? _right : _left;
        var target = SyncNavigation.Resolve(Config.SyncNavMode, oldPath, newPath, other.Model.CurrentPath);
        if (target is null) return;
        try
        {
            if (other.Model.FileSystem.Exists(target) && other.Model.FileSystem.IsDirectory(target))
                other.Model.NavigateTo(target);
        }
        catch (DirectoryNotFoundException)
        {
            // Целевой каталог недоступен — вторая панель остаётся на месте.
        }
    }

    /// <summary>Копировать выделенное во внутренний буфер (Ctrl+C).</summary>
    public ICommand CopyToClipboardCommand => new RelayCommand(() =>
    {
        var paths = GetSelectedItems().Select(e => e.FullPath).ToList();
        if (paths.Count == 0) return;
        Clipboard.SetCopy(paths);
        Active.StatusText = $"В буфер скопировано: {paths.Count}";
    });

    /// <summary>Вырезать выделенное во внутренний буфер (Ctrl+X).</summary>
    public ICommand CutToClipboardCommand => new RelayCommand(() =>
    {
        var paths = GetSelectedItems().Select(e => e.FullPath).ToList();
        if (paths.Count == 0) return;
        Clipboard.SetCut(paths);
        Active.StatusText = $"В буфер вырезано: {paths.Count}";
    });

    /// <summary>Вставить содержимое буфера в активный каталог (Ctrl+V).</summary>
    public ICommand PasteCommand => new RelayCommand(async () =>
    {
        if (!Clipboard.HasContent) return;
        // Разрешаем пути в элементы; пропавшие источники пропускаем
        // Разрешаем пути через ФС активной панели (может быть удалённой)
        var entries = Clipboard.Paths.Select(p => ResolveEntry(p, Active.FileSystem))
            .Where(e => e is not null).Select(e => e!).ToList();
        if (entries.Count == 0) { Clipboard.Clear(); Active.StatusText = "Буфер пуст"; return; }

        var overwrite = await UiHelpers.ConfirmOverwrite(Active.CurrentPath);
        var result = Clipboard.Operation == ClipboardOperation.Cut
            ? Active.Operations.Move(entries, Active.CurrentPath, overwrite, ReportProgress)
            : Active.Operations.Copy(entries, Active.CurrentPath, overwrite, ReportProgress);
        ReportResult(result);
        // После перемещения источник исчез — буфер больше не нужен
        if (Clipboard.Operation == ClipboardOperation.Cut) Clipboard.Clear();
        UpdateAll();
    });

    /// <summary>Копировать пути выделенного в системный буфер обмена (OPS-11).</summary>
    public ICommand CopyPathsToClipboardCommand => new RelayCommand(async () =>
    {
        var paths = GetSelectedItems().Select(e => e.FullPath).ToList();
        if (paths.Count == 0) return;
        await UiHelpers.SetClipboardText(ClipboardTextFormatter.Format(paths, ClipboardTextFormat.FullPaths));
        Active.StatusText = $"Пути скопированы в буфер обмена: {paths.Count}";
    });

    /// <summary>Копировать имена выделенного в системный буфер обмена (OPS-11).</summary>
    public ICommand CopyNamesToClipboardCommand => new RelayCommand(async () =>
    {
        var names = GetSelectedItems().Select(e => e.Name).ToList();
        if (names.Count == 0) return;
        await UiHelpers.SetClipboardText(ClipboardTextFormatter.Format(names, ClipboardTextFormat.Names));
        Active.StatusText = $"Имена скопированы в буфер обмена: {names.Count}";
    });

    /// <summary>Копировать пути в кавычках для командной оболочки (OPS-11).</summary>
    public ICommand CopyQuotedPathsCommand => new RelayCommand(async () =>
    {
        var paths = GetSelectedItems().Select(e => e.FullPath).ToList();
        if (paths.Count == 0) return;
        await UiHelpers.SetClipboardText(ClipboardTextFormatter.Format(paths, ClipboardTextFormat.QuotedPaths));
        Active.StatusText = $"Цитированные пути скопированы: {paths.Count}";
    });

    /// <summary>Предыдущий диск (Ctrl+PgUp).</summary>
    public ICommand PrevDriveCommand => new RelayCommand(() => SwitchDrive(-1));

    /// <summary>Следующий диск (Ctrl+PgDn).</summary>
    public ICommand NextDriveCommand => new RelayCommand(() => SwitchDrive(1));

    /// <summary>Новая вкладка (дублирует текущее состояние панелей).</summary>
    public ICommand NewTabCommand => new RelayCommand(() =>
    {
        TabSet.AddTab(_left.CurrentPath, _right.CurrentPath);
        AfterTabChange();
    });

    /// <summary>Закрыть активную вкладку (последнюю закрыть нельзя).</summary>
    public ICommand CloseTabCommand => new RelayCommand(() =>
    {
        if (TabSet.Count <= 1) return;
        TabSet.CloseTab(TabSet.ActiveIndex);
        AfterTabChange();
    });

    /// <summary>Следующая вкладка (Ctrl+Tab).</summary>
    public ICommand NextTabCommand => new RelayCommand(() =>
    {
        TabSet.NextTab();
        AfterTabChange();
    });

    /// <summary>Предыдущая вкладка (Ctrl+Shift+Tab).</summary>
    public ICommand PreviousTabCommand => new RelayCommand(() =>
    {
        TabSet.PreviousTab();
        AfterTabChange();
    });

    /// <summary>Переключиться на вкладку по индексу (щелчок по панели вкладок).</summary>
    public void SelectTab(int index)
    {
        TabSet.SelectTab(index);
        AfterTabChange();
    }

    /// <summary>Закрыть вкладку по индексу (крестик на вкладке).</summary>
    public void CloseTab(int index)
    {
        TabSet.CloseTab(index);
        AfterTabChange();
    }

    /// <summary>После смены вкладки: перестроить списки панелей и обновить статус.</summary>
    private void AfterTabChange()
    {
        _left.Refresh();
        _right.Refresh();
        UpdateAll();
    }

    /// <summary>Заголовок вкладки по индексу (имя каталога левой панели).</summary>
    public string GetTabTitle(int index)
    {
        var path = TabSet.Tabs[index].LeftPath;
        if (string.IsNullOrEmpty(path)) return $"Вкладка {index + 1}";
        var name = System.IO.Path.GetFileName(path.TrimEnd(
            System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    /// <summary>Открывает выбранный элемент: «..»/каталог — навигация,
    /// архив — запрос (как папку или внешней программой), файл — запуск.
    /// Файл внутри архива — извлечение во временный каталог и запуск.</summary>
    public void OpenEntry(FileEntry entry)
    {
        if (entry.IsParent)
        {
            Active.Model.GoUp();
        }
        else if (entry.IsDirectory)
        {
            SafeNavigate(() => Active.Model.NavigateTo(entry.FullPath));
        }
        else if (FiFM.Core.Archives.ArchivePath.IsArchive(Active.Model.CurrentPath))
        {
            // Файл внутри архива: извлекаем во временный каталог и запускаем
            OpenEntryFromArchive(entry);
        }
        else if (_archives.IsSupportedArchive(entry.FullPath))
        {
            // Архив на диске: спрашиваем, как открыть (стиль TC/MC)
            OpenArchiveDialog(entry);
        }
        else
        {
            _launcher.OpenFile(entry.FullPath);
        }
        UpdateAll();
    }

    /// <summary>Диалог открытия архива: как папку или внешней программой.</summary>
    private async void OpenArchiveDialog(FileEntry entry)
    {
        var answer = await UiHelpers.AskChoice(
            "Архив",
            $"«{entry.Name}» — архив. Как открыть?",
            "Открыть как папку", "Открыть внешней программой", "Отмена");
        switch (answer)
        {
            case 0:
                SafeNavigate(() => Active.Model.NavigateTo(
                    FiFM.Core.Archives.ArchivePath.IsArchive(entry.FullPath)
                        ? entry.FullPath
                        : DetectArchiveScheme(entry.FullPath)));
                break;
            case 1:
                _launcher.OpenFile(entry.FullPath);
                break;
        }
        UpdateAll();
    }

    /// <summary>Определяет схему пути архива по расширению (ARC-03: 7z/rar/zst — универсальная схема).</summary>
    private static string DetectArchiveScheme(string archiveFile)
    {
        var ext = System.IO.Path.GetExtension(archiveFile).ToLowerInvariant();
        if (ext == ".gz") return FiFM.Core.Archives.ArchivePath.Gz(archiveFile);
        if (ext == ".zip") return FiFM.Core.Archives.ArchivePath.Zip(archiveFile);
        return FiFM.Core.Archives.ArchivePath.Arc(archiveFile);
    }

    /// <summary>Извлекает файл из архива во временный каталог и открывает его.</summary>
    private void OpenEntryFromArchive(FileEntry entry)
    {
        try
        {
            var archivePath = Active.Model.CurrentPath;
            var archiveFile = FiFM.Core.Archives.ArchivePath.GetArchiveFile(archivePath)!;
            var entryName = entry.FullPath[(archivePath.Length + 1)..];
            var tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fifm_extract");
            Directory.CreateDirectory(tempDir);
            var target = System.IO.Path.Combine(tempDir, entry.Name);
            _archives.Extract(archiveFile, entryName, tempDir, overwrite: true);
            if (File.Exists(target)) _launcher.OpenFile(target);
        }
        catch (Exception ex)
        {
            Log.Error($"Извлечение из архива не удалось: {ex}", "Archives");
            Active.StatusText = "Ошибка извлечения: " + ex.Message;
        }
    }

    /// <summary>Выделить всё (Ctrl+A).</summary>
    public ICommand SelectAllCommand => new RelayCommand(() => { Active.Model.SelectAll(); SyncUiSelection(); UpdateAll(); });

    /// <summary>Инвертировать выделение (Ctrl+I).</summary>
    public ICommand InvertSelectionCommand => new RelayCommand(() => { Active.Model.InvertSelection(); SyncUiSelection(); UpdateAll(); });

    /// <summary>Показать/скрыть скрытые файлы (Ctrl+D).</summary>
    public ICommand ShowHiddenCommand => new RelayCommand(() =>
    {
        Active.ShowHidden = !Active.ShowHidden;
        SyncUiSelection();
        UpdateAll();
    });

    /// <summary>Запросить фильтр по маске (Ctrl+H).</summary>
    public ICommand FilterCommand => new RelayCommand(async () =>
    {
        var mask = await UiHelpers.AskText("Фильтр",
            "Маска имени (например *.txt, пусто — все):", Active.FilterMask ?? string.Empty);
        Active.FilterMask = mask;
        SyncUiSelection();
        UpdateAll();
    });

    /// <summary>Переключить активную панель (Tab).</summary>
    public ICommand SwitchPanelCommand => new RelayCommand(() => CursorInLeftPanel = !CursorInLeftPanel);

    /// <summary>Выход (Alt+F4).</summary>
    public ICommand ExitCommand => new RelayCommand(() =>
        (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown());

    // ======================== Вспомогательные ========================

    /// <summary>Выполняет навигацию, подавляя ошибки доступа.</summary>
    private void SafeNavigate(Action navigate)
    {
        try { navigate(); }
        catch (DirectoryNotFoundException) { /* каталог удалён — игнорируем */ }
        catch (Exception ex)
        {
            // Недоступный каталог (например, $RECYCLE.BIN, «Системная информация»):
            // сообщение в строке состояния вместо падения приложения
            Active.StatusText = "Не удалось открыть каталог: " + ex.Message;
        }
    }

    /// <summary>Выбранные элементы активной панели.</summary>
    private IReadOnlyList<FileEntry> GetSelectedItems()
        => Active.Model.Entries.Where(e => Active.Model.SelectedPaths.Contains(e.FullPath)).ToList();

    /// <summary>Открывает единственный выделенный элемент активной панели (контекстное меню).</summary>
    public void OpenSelectedEntry()
    {
        var entry = GetSingleSelected();
        if (entry is not null) OpenEntry(entry);
    }

    /// <summary>Единственный выделенный элемент или null.</summary>
    private FileEntry? GetSingleSelected()
    {
        var items = GetSelectedItems();
        return items.Count == 1 ? items[0] : null;
    }

    /// <summary>Переключается на предыдущий/следующий диск активной панели.</summary>
    private void SwitchDrive(int step)
    {
        var next = DriveService.NextDrive(Active.CurrentPath, Drives, step);
        if (next is not null)
        {
            SafeNavigate(() => Active.Model.NavigateTo(next));
            UpdateAll();
        }
    }

    /// <summary>Создаёт FileEntry по пути через указанную ФС; null если путь недоступен.</summary>
    private static FileEntry? ResolveEntry(string path, IFileSystem fs)
    {
        try
        {
            if (fs.IsDirectory(path))
            {
                var name = path.TrimEnd('/', '\\');
                name = name.Contains('/') || name.Contains('\\')
                    ? name[(name.LastIndexOfAny(['/', '\\']) + 1)..]
                    : name;
                if (string.IsNullOrEmpty(name)) name = path;
                return new FileEntry { FullPath = path, Name = name, IsDirectory = true };
            }
            if (fs.Exists(path))
                return new FileEntry
                {
                    FullPath = path,
                    Name = System.IO.Path.GetFileName(path),
                    IsDirectory = false,
                };
        }
        catch (Exception) { /* недоступный путь — пропускаем */ }
        return null;
    }

    /// <summary>Обновляет состояние обеих панелей и строку статуса.</summary>
    public void UpdateAll()
    {
        _left.UpdateStatus();
        _right.UpdateStatus();
    }

    /// <summary>Показывает прогресс операции в статус-баре активной панели.</summary>
    private void ReportProgress(FileOperationProgress progress)
    {
        // Операции синхронные, поэтому прямой сеттер безопасен в UI-потоке
        var name = string.IsNullOrEmpty(progress.CurrentName)
            ? "Готово"
            : $"{progress.Processed}/{progress.Total}: {progress.CurrentName}";
        Active.StatusText = name;
    }

    /// <summary>Показывает результат операции в статус-баре.</summary>
    private void ReportResult(OperationResult result)
    {
        if (result.Errors.Count == 0) return;
        Active.StatusText = string.Join("; ", result.Errors);
    }

    /// <summary>Синхронизирует выделение UI с моделью (вызывается после Refresh).</summary>
    public Action? SyncUiSelectionSetter { get; set; }

    private void SyncUiSelection() => SyncUiSelectionSetter?.Invoke();
}
