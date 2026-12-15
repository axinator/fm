namespace FiFM.Core;

/// <summary>
/// Каталог и установка плагинов (PLUG-03): установка DLL в каталог
/// plugins/, отключение/включение перемещением в подкаталог disabled/,
/// удаление. Все операции — через <see cref="IFileSystem"/>, чтобы
/// работал и для виртуальных каталогов.
/// </summary>
public sealed class PluginCatalogService
{
    private readonly IFileSystem _fs;
    private readonly string _pluginsDir;

    /// <summary>Каталог плагинов относительно базового (рядом с exe).</summary>
    public const string PluginsSubDir = "plugins";

    /// <summary>Подкаталог отключённых плагинов.</summary>
    public const string DisabledSubDir = "disabled";

    /// <param name="fs">Файловая система базового каталога.</param>
    /// <param name="baseDir">Базовый каталог (рядом с исполняемым файлом).</param>
    public PluginCatalogService(IFileSystem fs, string baseDir)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentException.ThrowIfNullOrEmpty(baseDir);
        _fs = fs;
        _pluginsDir = Path.Combine(baseDir, PluginsSubDir);
    }

    /// <summary>Полный путь к каталогу плагинов.</summary>
    public string PluginsDir => _pluginsDir;

    /// <summary>Полный путь к каталогу отключённых плагинов.</summary>
    public string DisabledDir => Path.Combine(_pluginsDir, DisabledSubDir);

    /// <summary>Имена DLL активных плагинов (без пути, отсортированы).</summary>
    public IReadOnlyList<string> ListActive() =>
        _fs.Exists(_pluginsDir)
            ? ListDlls(_pluginsDir)
            : [];

    /// <summary>Имена DLL отключённых плагинов.</summary>
    public IReadOnlyList<string> ListDisabled() =>
        _fs.Exists(DisabledDir)
            ? ListDlls(DisabledDir)
            : [];

    private IReadOnlyList<string> ListDlls(string dir) =>
        [.. _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: false))
            .Where(e => !e.IsDirectory && e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)];

    /// <summary>Устанавливает (копирует) DLL плагина в каталог плагинов.</summary>
    /// <param name="sourceDllPath">Полный путь к DLL-файлу плагина.</param>
    /// <returns>true — DLL скопирована; false — источник не DLL или не найден.</returns>
    public bool Install(string sourceDllPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(sourceDllPath);
        if (!sourceDllPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) return false;
        if (!_fs.Exists(sourceDllPath)) return false;
        var name = Path.GetFileName(sourceDllPath);
        _fs.CreateDirectory(_pluginsDir);
        var target = Path.Combine(_pluginsDir, name);
        _fs.DeleteFile(target); // перезапись при обновлении (PLUG-03: обновление = установка поверх)
        _fs.CopyFile(sourceDllPath, target, true);
        return true;
    }

    /// <summary>Отключает плагин: переносит DLL в каталог disabled/.</summary>
    public bool Disable(string pluginName)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginName);
        var source = Path.Combine(_pluginsDir, pluginName);
        if (!_fs.Exists(source)) return false;
        _fs.CreateDirectory(DisabledDir);
        _fs.DeleteFile(Path.Combine(DisabledDir, pluginName));
        _fs.Move(source, Path.Combine(DisabledDir, pluginName));
        return true;
    }

    /// <summary>Включает плагин: переносит DLL из disabled/ обратно.</summary>
    public bool Enable(string pluginName)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginName);
        var source = Path.Combine(DisabledDir, pluginName);
        if (!_fs.Exists(source)) return false;
        _fs.CreateDirectory(_pluginsDir);
        _fs.DeleteFile(Path.Combine(_pluginsDir, pluginName));
        _fs.Move(source, Path.Combine(_pluginsDir, pluginName));
        return true;
    }

    /// <summary>Удаляет DLL плагина (активного или отключённого).</summary>
    public bool Uninstall(string pluginName)
    {
        ArgumentException.ThrowIfNullOrEmpty(pluginName);
        foreach (var dir in new[] { _pluginsDir, DisabledDir })
        {
            var file = Path.Combine(dir, pluginName);
            if (_fs.Exists(file))
            {
                _fs.DeleteFile(file);
                return true;
            }
        }
        return false;
    }
}
