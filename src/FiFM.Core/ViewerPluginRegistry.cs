using FiFM.Core.Plugins;

namespace FiFM.Core;

/// <summary>
/// Реестр плагинов просмотра (VIEW-09): сопоставляет файловые маски
/// («*.log», «*.dump») с <see cref="IListerPlugin"/> и подбирает плагин
/// для файла. Дубликаты имён игнорируются; маски сопоставляются
/// регистронезависимо, поддержка «*» в середине маски не требуется —
/// только суффикс после последней «*».
/// </summary>
public sealed class ViewerPluginRegistry
{
    private readonly List<(IListerPlugin Plugin, string Mask)> _plugins = [];

    /// <summary>Число зарегистрированных плагинов.</summary>
    public int Count => _plugins.Count;

    /// <summary>Зарегистрированные плагины (копия).</summary>
    public IReadOnlyList<IListerPlugin> Plugins => _plugins.ConvertAll(p => p.Plugin);

    /// <summary>
    /// Регистрирует плагин по его маскам имён. Плагин с уже известным
    /// именем игнорируется; null/пустые маски — плагин без масок
    /// (используется только через <see cref="CanShowAny"/>).
    /// </summary>
    public void Register(IListerPlugin plugin)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (_plugins.Any(p => string.Equals(p.Plugin.Name, plugin.Name, StringComparison.Ordinal)))
            return; // дубликат имени — не регистрируем
        foreach (var mask in plugin.Extensions)
            _plugins.Add((plugin, mask ?? string.Empty));
        if (plugin.Extensions.Count == 0)
            _plugins.Add((plugin, string.Empty));
    }

    /// <summary>
    /// Подбирает плагин для файла: первая совпавшая маска
    /// (регистронезависимо), иначе null.
    /// </summary>
    public IListerPlugin? Resolve(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var name = System.IO.Path.GetFileName(path);
        foreach (var (plugin, mask) in _plugins)
        {
            if (Matches(mask, name))
                return plugin;
        }
        return null;
    }

    /// <summary>Есть ли плагин, способный показать этот файл.</summary>
    public bool CanShowAny(string path) => Resolve(path) != null;

    /// <summary>Совпадение имени с маской вида «*.log» (суффикс после «*»).</summary>
    private static bool Matches(string mask, string name)
    {
        if (string.IsNullOrEmpty(mask)) return false;
        var star = mask.IndexOf('*');
        if (star < 0)
            return string.Equals(mask, name, StringComparison.OrdinalIgnoreCase);
        var suffix = mask[(star + 1)..];
        return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }
}