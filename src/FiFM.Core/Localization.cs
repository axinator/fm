namespace FiFM.Core;

/// <summary>Язык интерфейса (UI-04).</summary>
public enum UiLanguage
{
    /// <summary>Русский (по умолчанию).</summary>
    Ru,

    /// <summary>English.</summary>
    En,
}

/// <summary>
/// Локализация интерфейса (UI-04): словарь ключ → переводы.
/// Неизвестный ключ возвращает сам ключ (безопасная деградация);
/// отсутствующий перевод выбранного языка — фолбэк на русский.
/// </summary>
public sealed class LocalizationService
{
    private readonly Dictionary<string, Dictionary<UiLanguage, string>> _entries = new(StringComparer.Ordinal);

    /// <summary>Текущий язык интерфейса.</summary>
    public UiLanguage Language { get; private set; } = UiLanguage.Ru;

    /// <summary>Меняет язык интерфейса.</summary>
    public void SetLanguage(UiLanguage language) => Language = language;

    /// <summary>Регистрирует переводы ключа (для каждого языка — при наличии).</summary>
    public void Register(string key, IReadOnlyDictionary<UiLanguage, string> translations)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(translations);
        _entries[key] = new Dictionary<UiLanguage, string>(translations);
    }

    /// <summary>Переводит ключ на текущем языке (фолбэк: выбранный язык → русский → ключ).</summary>
    public string T(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        if (!_entries.TryGetValue(key, out var map)) return key;
        if (map.TryGetValue(Language, out var text)) return text;
        if (map.TryGetValue(UiLanguage.Ru, out var ru)) return ru;
        return key;
    }

    /// <summary>Стандартный набор переводов ключевых надписей интерфейса.</summary>
    public static LocalizationService CreateDefault()
    {
        var svc = new LocalizationService();
        void Add(string key, string ru, string en) =>
            svc.Register(key, new Dictionary<UiLanguage, string>
            {
                [UiLanguage.Ru] = ru,
                [UiLanguage.En] = en,
            });

        Add("Menu.File", "Файлы", "File");
        Add("Menu.View", "Вид", "View");
        Add("Menu.Commands", "Команды", "Commands");
        Add("Menu.Settings", "Настройки", "Settings");
        Add("Button.Ok", "ОК", "OK");
        Add("Button.Cancel", "Отмена", "Cancel");
        Add("Button.Apply", "Применить", "Apply");
        Add("Status.Ready", "Готово", "Ready");
        Add("Status.Refreshed", "Список обновлён", "List refreshed");
        Add("Dialog.ConfirmDelete", "Удалить выбранные элементы?", "Delete selected items?");
        Add("Search.Title", "Поиск файлов", "File search");
        Add("Sync.Title", "Синхронизация каталогов", "Directory synchronization");
        return svc;
    }
}
