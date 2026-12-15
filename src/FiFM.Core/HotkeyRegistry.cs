namespace FiFM.Core;

/// <summary>Привязка команды к жесту (идентификатор + заголовок + gesture-строка).</summary>
public sealed record HotkeyBinding(string CommandId, string Title, string Gesture);

/// <summary>
/// Реестр горячих клавиш (UI-03, этап 25): каталог команд с жестами по умолчанию,
/// пользовательские переопределения, пресеты и поиск конфликтов.
/// Жест — строка вида «Ctrl+Shift+E» (модификаторы через «+», затем ключ).
/// </summary>
public sealed class HotkeyRegistry
{
    /// <summary>Каталог команд по умолчанию (id = свойство команды в MainViewModel).</summary>
    public static readonly IReadOnlyList<HotkeyBinding> Defaults =
    [
        new("RenameCommand", "Переименовать", "F2"),
        new("ViewCommand", "Просмотр", "F3"),
        new("EditCommand", "Редактировать", "F4"),
        new("CopyCommand", "Копировать…", "F5"),
        new("MoveCommand", "Переместить…", "F6"),
        new("NewFolderCommand", "Новая папка", "F7"),
        new("DeleteCommand", "Удалить", "F8"),
        new("SettingsCommand", "Настройки", "F9"),
        new("SyncCommand", "Синхронизация каталогов", "F10"),
        new("ToggleCommandBarCommand", "Панель команд", "F11"),
        new("ToggleQuickViewCommand", "Быстрый просмотр", "Ctrl+Q"),
        new("ToggleInfoPanelCommand", "Информационная панель", "Ctrl+L"),
        new("FlatViewCommand", "Плоский вид", "Ctrl+Shift+B"),
        new("OpenCommandPaletteCommand", "Палитра команд", "F12"),
        new("NewFileCommand", "Новый файл", "Ctrl+N"),
        new("SelectAllCommand", "Выделить всё", "Ctrl+A"),
        new("InvertSelectionCommand", "Инвертировать выделение", "Ctrl+I"),
        new("CopyToClipboardCommand", "Копировать в буфер", "Ctrl+C"),
        new("CutToClipboardCommand", "Вырезать в буфер", "Ctrl+X"),
        new("PasteCommand", "Вставить", "Ctrl+V"),
        new("MultiRenameCommand", "Массовое переименование", "Ctrl+M"),
        new("TreeCommand", "Дерево каталогов", "Ctrl+B"),
        new("HotlistCommand", "Горячий список", "Ctrl+T"),
        new("PrevDriveCommand", "Предыдущий диск", "Ctrl+PageUp"),
        new("NextDriveCommand", "Следующий диск", "Ctrl+PageDown"),
        new("SearchCommand", "Поиск файлов", "Alt+F7"),
        new("SearchReplaceCommand", "Поиск и замена в файлах", "Ctrl+Shift+F"),
        new("PropertiesCommand", "Свойства", "Alt+Enter"),
        new("BackCommand", "Назад", "Alt+Left"),
        new("ForwardCommand", "Вперёд", "Alt+Right"),
        new("UpCommand", "Выше по дереву", "Back"),
        new("SwitchPanelCommand", "Сменить панель", "Tab"),
        new("RefreshCommand", "Обновить", "Ctrl+R"),
        new("TerminalCommand", "Терминал", "Ctrl+O"),
        new("DiffCommand", "Сравнить файлы", "Ctrl+Shift+D"),
        new("NewTabCommand", "Новая вкладка", "Ctrl+Shift+N"),
        new("CloseTabCommand", "Закрыть вкладку", "Ctrl+W"),
        new("NextTabCommand", "Следующая вкладка", "Ctrl+Tab"),
        new("PreviousTabCommand", "Предыдущая вкладка", "Ctrl+Shift+Tab"),
        new("DatesCommand", "Дата и время", "Ctrl+Shift+E"),
        new("AttributesCommand", "Атрибуты", "Ctrl+Shift+T"),
        new("ShowInExplorerCommand", "Показать в проводнике", "Ctrl+Shift+O"),
        new("PluginsCommand", "Плагины и настройки", "Ctrl+Shift+G"),
        new("ConnectCommand", "Подключиться к серверу", "Ctrl+F8"),
        new("PackCommand", "Упаковать в ZIP", "Ctrl+P"),
        new("ShowHiddenCommand", "Показать/скрыть скрытые файлы", "Ctrl+D"),
        new("FilterCommand", "Фильтр по маске", "Ctrl+H"),
        new("HotkeysCommand", "Редактор горячих клавиш…", "Ctrl+Shift+K"),
        new("ExitCommand", "Выход", "Alt+F4"),
    ];

    /// <summary>Пользовательские переопределения: id команды → жест.</summary>
    private readonly Dictionary<string, string> _overrides = new(StringComparer.Ordinal);

    /// <summary>Именованные пресеты переопределений: имя → (id → жест).</summary>
    private readonly Dictionary<string, Dictionary<string, string>> _presets = new(StringComparer.Ordinal);

    /// <summary>Полный список команд с текущими жестами (переопределённые — свои).</summary>
    public List<HotkeyBinding> Current =>
        [.. Defaults.Select(d => d with { Gesture = GetGesture(d.CommandId) })];

    /// <summary>Текущий жест команды: переопределение или значение по умолчанию.</summary>
    public string GetGesture(string commandId) =>
        _overrides.TryGetValue(commandId, out var g) ? g
            : Defaults.FirstOrDefault(d => d.CommandId == commandId)?.Gesture ?? string.Empty;

    /// <summary>Есть ли пользовательское переопределение для команды.</summary>
    public bool IsOverridden(string commandId) => _overrides.ContainsKey(commandId);

    /// <summary>Назначить жест; пустая строка снимает переопределение (возврат к умолчанию).</summary>
    public bool SetGesture(string commandId, string gesture)
    {
        if (string.IsNullOrEmpty(gesture))
        {
            // Пустая строка — снятие переопределения (возврат к дефолту)
            _overrides.Remove(commandId);
            return true;
        }
        if (!IsValidGesture(gesture))
            return false;
        _overrides[commandId] = gesture;
        return true;
    }

    /// <summary>Снять переопределение одной команды.</summary>
    public void Reset(string commandId) => _overrides.Remove(commandId);

    /// <summary>Снять все переопределения.</summary>
    public void ResetAll() => _overrides.Clear();

    /// <summary>Число активных переопределений.</summary>
    public int OverrideCount => _overrides.Count;

    /// <summary>
    /// Жесты, назначенные более чем одной команде (включая пересечения
    /// переопределений с дефолтами других команд).
    /// </summary>
    public IReadOnlyList<string> FindConflicts()
    {
        var groups = Current
            .Where(b => !string.IsNullOrEmpty(b.Gesture))
            .GroupBy(b => b.Gesture, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .OrderBy(g => g, StringComparer.Ordinal);
        return [.. groups];
    }

    /// <summary>Проверка формата жеста: «[Мод+]*Ключ», модификаторы — Ctrl/Shift/Alt/Win.</summary>
    public static bool IsValidGesture(string? gesture)
    {
        if (string.IsNullOrWhiteSpace(gesture))
            return false;
        var parts = gesture.Split('+', StringSplitOptions.None);
        if (parts.Length == 0 || string.IsNullOrEmpty(parts[^1]))
            return false; // ключ отсутствует («Ctrl+» — ошибка)
        var modifiers = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i] is not ("Ctrl" or "Shift" or "Alt" or "Win") || !modifiers.Add(parts[i]))
                return false; // неверный или повторяющийся модификатор
        }
        return true; // ключ (последний токен) непустой — принимаем
    }

    /// <summary>Сохранить текущие переопределения в именованный пресет.</summary>
    public void SavePreset(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _presets[name] = new Dictionary<string, string>(_overrides, StringComparer.Ordinal);
    }

    /// <summary>Применить пресет: заменяет все текущие переопределения.</summary>
    public bool ApplyPreset(string name)
    {
        if (!_presets.TryGetValue(name, out var preset))
            return false;
        _overrides.Clear();
        foreach (var (id, gesture) in preset)
            _overrides[id] = gesture;
        return true;
    }

    /// <summary>Удалить пресет.</summary>
    public bool DeletePreset(string name) => _presets.Remove(name);

    /// <summary>Имена пресетов (отсортированные).</summary>
    public IReadOnlyList<string> PresetNames => [.. _presets.Keys.OrderBy(k => k, StringComparer.Ordinal)];

    /// <summary>Экспорт переопределений (для сохранения в конфигурацию).</summary>
    public Dictionary<string, string> ExportOverrides() => new(_overrides, StringComparer.Ordinal);

    /// <summary>Импорт переопределений (заменяет текущие); некорректные жесты пропускаются.</summary>
    public void ImportOverrides(IEnumerable<KeyValuePair<string, string>> overrides)
    {
        ArgumentNullException.ThrowIfNull(overrides);
        _overrides.Clear();
        foreach (var (id, gesture) in overrides)
        {
            if (!string.IsNullOrEmpty(gesture) && IsValidGesture(gesture))
                _overrides[id] = gesture;
        }
    }
}
