using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.Versioning;

namespace FiFM.Core.Plugins;

/// <summary>
/// Маркерный интерфейс всех плагинов FiFM. Плагин — сборка из каталога
/// plugins/ с типами, реализующими один или несколько плагиновых интерфейсов
/// (<see cref="IFileSystemPlugin"/>, <see cref="IListerPlugin"/> и т.д.).
/// </summary>
public interface IFiFMPlugin
{
    /// <summary>Уникальное имя плагина (как в Total Commander wcx/wdx).</summary>
    string Name { get; }

    /// <summary>Версия плагина (семантическая, например «1.2.0»). Пустая — не задана.</summary>
    string Version { get; }

    /// <summary>Краткое описание для диалога плагинов.</summary>
    string Description { get; }
}

/// <summary>
/// Плагин файловой системы (аналог wfx/IFsPlugin, этап 13 + этап 16):
/// создаёт <see cref="IFileSystem"/> по параметрам подключения.
/// </summary>
public interface IFileSystemPlugin : IFiFMPlugin
{
    /// <summary>Протокол подключения («ftp», «sftp», …) для диалога подключения.</summary>
    string Protocol { get; }

    /// <summary>Создаёт файловую систему по параметрам; null — параметр не подходит плагину.</summary>
    /// <param name="host">Хост сервера.</param>
    /// <param name="port">Порт (0 — стандартный).</param>
    /// <param name="user">Пользователь.</param>
    /// <param name="password">Пароль.</param>
    /// <param name="initialPath">Начальный каталог.</param>
    IFileSystem? CreateFileSystem(string host, int port, string user, string password, string initialPath);
}

/// <summary>
/// Плагин просмотра (аналог wlx/IListerPlugin): показывает содержимое
/// файлов, которые FiFM не умеет открывать сам.
/// </summary>
public interface IListerPlugin : IFiFMPlugin
{
    /// <summary>Маски имён файлов, которые плагин умеет показывать («*.log», «*.dump»).</summary>
    IReadOnlyList<string> Extensions { get; }

    /// <summary>Проверяет, может ли плагин показать этот файл.</summary>
    bool CanShow(string path);

    /// <summary>Возвращает текст для просмотра (ограничение объёма — на стороне FiFM).</summary>
    string Show(string path, long maxBytes);
}

/// <summary>
/// Плагин контента (аналог wdx/IContentPlugin): добавляет колонки
/// и атрибуты в списки панелей.
/// </summary>
public interface IContentPlugin : IFiFMPlugin
{
    /// <summary>Имя добавляемой колонки (например «Комментарий», «Альбом»).</summary>
    string ColumnName { get; }

    /// <summary>Значение колонки для файла; пустая строка — нет данных.</summary>
    string GetValue(FileEntry entry);
}

/// <summary>Описанный в манифесте плагин: имя, версия и путь к сборке.</summary>
/// <param name="Name">Имя плагина.</param>
/// <param name="Version">Версия плагина.</param>
/// <param name="AssemblyPath">Полный путь к DLL.</param>
public readonly record struct PluginInfo(string Name, string Version, string AssemblyPath);

/// <summary>
/// Менеджер плагинов (этап 16): загружает сборки из каталога plugins/
/// в изолированный <see cref="AssemblyLoadContext"/>, находит типы,
/// реализующие плагиновые интерфейсы, и предоставляет их приложению.
/// Ошибки загрузки одной сборки не мешают остальным.
/// </summary>
public sealed class PluginManager : IDisposable
{
    /// <summary>Версия API плагинов, поддерживаемая этим приложением.</summary>
    public const int SupportedApiVersion = 1;

    /// <summary>Загруженные плагины (по одному экземпляру на найденный тип).</summary>
    public IReadOnlyList<IFiFMPlugin> Plugins => _plugins;

    private readonly List<IFiFMPlugin> _plugins = [];
    private readonly List<AssemblyLoadContext> _contexts = [];

    /// <summary>
    /// Загружает все *.dll из каталога <paramref name="pluginsDir"/>.
    /// Отсутствующий каталог — пустой список плагинов (ошибки нет).
    /// </summary>
    public IReadOnlyList<IFiFMPlugin> LoadFromDirectory(string pluginsDir)
    {
        if (!Directory.Exists(pluginsDir)) return [];

        foreach (var dll in Directory.EnumerateFiles(pluginsDir, "*.dll", SearchOption.TopDirectoryOnly))
        {
            try
            {
                LoadAssembly(dll);
            }
            catch (Exception)
            {
                // Повреждённая/чужая сборка не должна ронять менеджер
            }
        }
        return _plugins;
    }

    /// <summary>Загружает одну сборку и её плагины.</summary>
    /// <exception cref="Exception">Сборка не может быть загружена или не содержит плагинов.</exception>
    public void LoadAssembly(string assemblyPath)
    {
        var context = new PluginLoadContext(assemblyPath);
        _contexts.Add(context);

        Assembly assembly;
        try
        {
            assembly = context.LoadFromAssemblyPath(assemblyPath);
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException)
        {
            throw new InvalidDataException($"Сборка не является управляемой DLL: {assemblyPath}", ex);
        }

        var found = 0;
        foreach (var type in SafeGetTypes(assembly))
        {
            if (!typeof(IFiFMPlugin).IsAssignableFrom(type) || type.IsInterface || type.IsAbstract) continue;
            if (Activator.CreateInstance(type) is not IFiFMPlugin plugin) continue;
            _plugins.Add(plugin);
            found++;
        }
        if (found == 0)
            throw new InvalidDataException($"В сборке нет плагинов FiFM: {assemblyPath}");
    }

    /// <summary>
    /// Проверяет версию API плагина: плагин совместим, если его
    /// <see cref="IFiFMPlugin.Version"/> начинается с мажорной версии
    /// <see cref="SupportedApiVersion"/> («1.x» — ок, «2.x» — нет).
    /// </summary>
    public static bool IsVersionCompatible(string pluginVersion)
    {
        var major = pluginVersion.Split('.')[0];
        return int.TryParse(major, out var v) && v == SupportedApiVersion;
    }

    /// <summary>Информация о всех загруженных плагинах (для отчёта/диалога).</summary>
    public IReadOnlyList<PluginInfo> Describe() =>
        [.. _plugins.Select(p => new PluginInfo(p.Name, p.Version, string.Empty))];

    /// <inheritdoc/>
    public void Dispose()
    {
        // AssemblyLoadContext unloadable после GC; достаточно ссылки на загрузку
        _plugins.Clear();
        _contexts.Clear();
        GC.SuppressFinalize(this);
    }

    /// <summary>Безопасно получает типы сборки (иначе ReflectionTypeLoadException).</summary>
    private static Type[] SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return [.. ex.Types.OfType<Type>()];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>
    /// Изолированный загрузчик сборок плагинов: плагин видит типы FiFM.Core
    /// (через базовый загрузчик) и свои собственные зависимости.
    /// </summary>
    private sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver _resolver;

        /// <summary>Создаёт загрузчик для указанной сборки.</summary>
        public PluginLoadContext(string assemblyPath)
            : base(isCollectible: true)
        {
            _resolver = new AssemblyDependencyResolver(assemblyPath);
        }

        /// <inheritdoc/>
        protected override Assembly? Load(AssemblyName assemblyName)
        {
            // Свой зависимости плагина — из его каталога; остальное — из базового загрузчика
            var path = _resolver.ResolveAssemblyToPath(assemblyName);
            return path is null ? null : LoadFromAssemblyPath(path);
        }
    }
}