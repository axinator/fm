using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiFM.Core;

/// <summary>Режим темы оформления интерфейса.</summary>
public enum AppTheme
{
    /// <summary>Как в системных настройках ОС.</summary>
    System,

    /// <summary>Светлая тема.</summary>
    Light,

    /// <summary>Тёмная тема.</summary>
    Dark,
}

/// <summary>Настройки одной панели: каталог, сортировка.</summary>
public sealed class PanelConfig
{
    /// <summary>Последний открытый каталог панели.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Столбец сортировки.</summary>
    public SortColumn SortColumn { get; set; } = SortColumn.Name;

    /// <summary>Направление сортировки (true — по убыванию).</summary>
    public bool SortDescending { get; set; }

    /// <summary>Режим отображения панели (PNL-04).</summary>
    public PanelViewModes.ViewMode ViewMode { get; set; } = PanelViewModes.ViewMode.Details;
}

/// <summary>Сохранённые параметры подключения к удалённой ФС (без пароля).</summary>
public sealed class RemoteFsConfig
{
    /// <summary>Протокол подключения (Ftp/Ftps/Sftp).</summary>
    public Remote.FsProtocol Protocol { get; set; } = Remote.FsProtocol.Ftp;

    /// <summary>Хост сервера.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Порт (0 — стандартный для протокола).</summary>
    public int Port { get; set; }

    /// <summary>Начальный каталог на сервере.</summary>
    public string Path { get; set; } = "/";

    /// <summary>Имя пользователя.</summary>
    public string User { get; set; } = "anonymous";

    /// <summary>Полная копия конфигурации (пароль не сохраняется на диск).</summary>
    public RemoteFsConfig Clone() => new()
    {
        Protocol = Protocol,
        Host = Host,
        Port = Port,
        Path = Path,
        User = User,
    };
}

/// <summary>
/// Пользовательская конфигурация приложения.
/// Сохраняется между запусками в JSON-файл (см. <see cref="JsonConfigStore"/>).
/// </summary>
public sealed class AppConfig
{
    /// <summary>Показывать скрытые файлы на обеих панелях.</summary>
    public bool ShowHidden { get; set; }

    /// <summary>Спрашивать подтверждение перед удалением (F8).</summary>
    public bool ConfirmDelete { get; set; } = true;

    /// <summary>
    /// Удалять в корзину ОС вместо безвозвратного удаления (OPS-04).
    /// Действует только для локальных ФС и поддерживаемых ОС.
    /// </summary>
    public bool UseRecycleBin { get; set; } = true;

    /// <summary>Тема оформления: системная, светлая или тёмная.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Настройки левой панели.</summary>
    public PanelConfig Left { get; set; } = new();

    /// <summary>Настройки правой панели.</summary>
    public PanelConfig Right { get; set; } = new();

    /// <summary>Правила подсветки имён файлов (стиль TC/MC «filehighlight»).</summary>
    public List<HighlightRule> HighlightRules { get; set; } = [];

    /// <summary>Раскладка столбцов панелей (порядок, видимость, заголовки).</summary>
    public List<ColumnModel> Columns { get; set; } = [];

    /// <summary>Горячий список (Hotlist) в формате JSON (см. HotlistService).</summary>
    public string HotlistJson { get; set; } = string.Empty;

    /// <summary>Набор вкладок панелей (см. TabSetModel). Пуст — одна вкладка по Left/Right.</summary>
    public List<PanelTab> Tabs { get; set; } = [];

    /// <summary>Индекс активной вкладки при следующем запуске.</summary>
    public int ActiveTabIndex { get; set; }

    /// <summary>Сохранённые подключения к удалённым ФС (пароль не сохраняется).</summary>
    public List<RemoteFsConfig> RemoteConnections { get; set; } = [];

    /// <summary>Пользовательские команды палитры (CMD-03): имя + шаблон с плейсхолдерами.</summary>
    public List<UserCommandEntry> UserCommands { get; set; } = [];

    /// <summary>Панель кнопок пользователя (CMD-04): подпись + шаблон команды.</summary>
    public List<ButtonBarEntry> ButtonBar { get; set; } = [];

    /// <summary>Внешние инструменты «Открыть с помощью» (CMD-07).</summary>
    public List<ExternalToolEntry> ExternalTools { get; set; } = [];

    /// <summary>Режим синхронной навигации панелей (PNL-09).</summary>
    public SyncNavigation.SyncNavMode SyncNavMode { get; set; } = SyncNavigation.SyncNavMode.Off;

    /// <summary>Метки и рейтинг файлов (PNL-08): JSON-словарь TagService.</summary>
    public string TagsJson { get; set; } = string.Empty;

    /// <summary>Раскладки колонок per-folder (PNL-07): JSON ColumnPresetStore.ToJson().</summary>
    public string ColumnPresetsJson { get; set; } = string.Empty;

    /// <summary>Переопределения горячих клавиш (id команды → жест, UI-03).</summary>
    public Dictionary<string, string> HotkeyOverrides { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Сохранённые профили поиска (SRCH-02): JSON-список SearchProfile.</summary>
    public string SearchProfilesJson { get; set; } = string.Empty;

    /// <summary>Сохранённые профили синхронизации (SYNC-03): JSON-список SyncProfile.</summary>
    public string SyncProfilesJson { get; set; } = string.Empty;

    /// <summary>Пользовательские скины (UI-01): JSON-список Skin.</summary>
    public string SkinsJson { get; set; } = string.Empty;

    /// <summary>Имя активного скина (UI-01); пустое — базовая тема без скина.</summary>
    public string ActiveSkin { get; set; } = string.Empty;

    /// <summary>Язык интерфейса (UI-04): русский по умолчанию.</summary>
    public UiLanguage Language { get; set; } = UiLanguage.Ru;

    /// <summary>Настройки плагинов (PLUG-05): имя плагина → произвольный JSON.</summary>
    public Dictionary<string, string> PluginSettings { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Глубокая копия конфигурации (для редактирования в диалоге).</summary>
    public AppConfig Clone() => new()
    {
        ShowHidden = ShowHidden,
        ConfirmDelete = ConfirmDelete,
        UseRecycleBin = UseRecycleBin,
        Theme = Theme,
        Left = new PanelConfig
        {
            Path = Left.Path,
            SortColumn = Left.SortColumn,
            SortDescending = Left.SortDescending,
            ViewMode = Left.ViewMode,
        },
        Right = new PanelConfig
        {
            Path = Right.Path,
            SortColumn = Right.SortColumn,
            SortDescending = Right.SortDescending,
            ViewMode = Right.ViewMode,
        },
        HighlightRules = HighlightRules.Select(r => r.Clone()).ToList(),
        Columns = Columns.Select(c => c.Clone()).ToList(),
        HotlistJson = HotlistJson,
        Tabs = Tabs.Select(t => t.Clone()).ToList(),
        ActiveTabIndex = ActiveTabIndex,
        RemoteConnections = RemoteConnections.Select(r => r.Clone()).ToList(),
        HotkeyOverrides = new Dictionary<string, string>(HotkeyOverrides, StringComparer.Ordinal),
        SearchProfilesJson = SearchProfilesJson,
        SyncProfilesJson = SyncProfilesJson,
        SkinsJson = SkinsJson,
        ActiveSkin = ActiveSkin,
        Language = Language,
        SyncNavMode = SyncNavMode,
        TagsJson = TagsJson,
        ColumnPresetsJson = ColumnPresetsJson,
        PluginSettings = new Dictionary<string, string>(PluginSettings, StringComparer.Ordinal),
    };
}

/// <summary>Хранилище конфигурации: загрузка и сохранение.</summary>
public interface IConfigStore
{
    /// <summary>Загрузить конфигурацию; при отсутствии/ошибке — значения по умолчанию.</summary>
    AppConfig Load();

    /// <summary>Сохранить конфигурацию (создавая каталог при необходимости).</summary>
    void Save(AppConfig config);
}

/// <summary>
/// JSON-хранилище конфигурации. Файл по умолчанию:
/// Windows — %APPDATA%\FiFM\config.json; Unix — ~/.config/fifm/config.json.
/// </summary>
public sealed class JsonConfigStore : IConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    private readonly string _filePath;

    /// <summary>Хранилище по пути умолчанию (%APPDATA% / ~/.config).</summary>
    public JsonConfigStore() : this(DefaultPath) { }

    /// <summary>Хранилище по произвольному пути (используется в тестах).</summary>
    public JsonConfigStore(string filePath) => _filePath = filePath;

    /// <summary>Путь файла конфигурации по умолчанию.</summary>
    public static string DefaultPath =>
        Path.Combine(ConfigDirectory, "config.json");

    /// <summary>Каталог конфигурации: %APPDATA%\FiFM или ~/.config/fifm.</summary>
    public static string ConfigDirectory
    {
        get
        {
            var baseDir = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("APPDATA")
                : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME")
                  ?? Path.Combine(
                      Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            return Path.Combine(baseDir ?? ".", OperatingSystem.IsWindows() ? "FiFM" : "fifm");
        }
    }

    /// <inheritdoc />
    public AppConfig Load()
    {
        try
        {
            if (!File.Exists(_filePath)) return new AppConfig();
            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<AppConfig>(json, Options) ?? new AppConfig();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            // Повреждённый/недоступный файл — стартуем с значений по умолчанию;
            // ArgumentException — невалидный UTF-16 (неспаренные суррогаты) при транскодировании
            return new AppConfig();
        }
    }

    /// <inheritdoc />
    public void Save(AppConfig config)
    {
        var dir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(_filePath, JsonSerializer.Serialize(config, Options));
    }
}
