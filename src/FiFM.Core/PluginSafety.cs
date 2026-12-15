using System.Text.Json;
using FiFM.Core.Plugins;

namespace FiFM.Core;

/// <summary>
/// Устойчивые обёртки над вызовами плагинов (PLUG-01): любой сбой
/// плагина (исключение, зависание) не должен влиять на приложение —
/// вызов ограничивается таймаутом и перехватом исключений.
/// </summary>
public static class PluginSafety
{
    /// <summary>Таймаут вызова плагина по умолчанию (мс).</summary>
    public const int DefaultTimeoutMs = 3000;

    /// <summary>
    /// Выполняет вызов плагина с таймаутом и перехватом исключений.
    /// Возвращает значение по умолчанию при сбое или таймауте.
    /// </summary>
    public static T SafeInvoke<T>(Func<T> call, T fallback, int timeoutMs = DefaultTimeoutMs)
    {
        try
        {
            var task = Task.Run(call);
            if (task.Wait(timeoutMs)) return task.Result;
            return fallback; // таймаут — плагин «завис», результат не используется
        }
        catch (Exception)
        {
            return fallback;
        }
    }

    /// <summary>Вызывает плагин без результата (аналог SafeInvoke).</summary>
    public static bool SafeInvoke(Action call, int timeoutMs = DefaultTimeoutMs)
    {
        try
        {
            var task = Task.Run(call);
            return task.Wait(timeoutMs);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Безопасно показывает файл ILister-плагина: при исключении или
    /// таймауте возвращает текст с описанием ошибки.
    /// </summary>
    public static string ShowSafely(IListerPlugin plugin, string path, long maxBytes, int timeoutMs = DefaultTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return SafeInvoke(() => plugin.Show(path, maxBytes), $"Плагин «{plugin.Name}» не смог показать файл.", timeoutMs);
    }

    /// <summary>
    /// Безопасно получает значение колонки IContent-плагина;
    /// при сбое возвращает пустую строку (колонка пустая).
    /// </summary>
    public static string GetValueSafely(IContentPlugin plugin, FileEntry entry, int timeoutMs = DefaultTimeoutMs)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return SafeInvoke(() => plugin.GetValue(entry), string.Empty, timeoutMs);
    }
}

/// <summary>
/// Настройки плагинов (PLUG-05): хранение пар «имя плагина → JSON»
/// в конфигурации приложения. Невалидный JSON игнорируется.
/// </summary>
public static class PluginSettingsStore
{
    /// <summary>Получает настройку плагина; null — не задана или невалидна.</summary>
    public static string? Get(AppConfig config, string pluginName)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrEmpty(pluginName);
        return config.PluginSettings.TryGetValue(pluginName, out var json) ? json : null;
    }

    /// <summary>Сохраняет настройку плагина (валидирует JSON).</summary>
    /// <exception cref="ArgumentException">Значение не является JSON.</exception>
    public static void Set(AppConfig config, string pluginName, string json)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentException.ThrowIfNullOrEmpty(pluginName);
        ArgumentNullException.ThrowIfNull(json);
        try { using var _ = JsonDocument.Parse(json); }
        catch (JsonException ex)
        {
            throw new ArgumentException("Настройка плагина должна быть корректным JSON", ex);
        }
        config.PluginSettings[pluginName] = json;
    }

    /// <summary>Удаляет настройку плагина; возвращает true, если она была.</summary>
    public static bool Remove(AppConfig config, string pluginName)
    {
        ArgumentNullException.ThrowIfNull(config);
        return config.PluginSettings.Remove(pluginName);
    }

    /// <summary>Читает настройку плагина как тип T; null при отсутствии/ошибке.</summary>
    public static T? GetTyped<T>(AppConfig config, string pluginName) where T : class
    {
        var json = Get(config, pluginName);
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<T>(json); }
        catch (JsonException) { return null; }
    }
}
