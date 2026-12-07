using FiFM.Core.Plugins;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты этапа 16 — плагин-архитектура (аналог TC wcx/wlx/wdx):
/// загрузка сборки-плагина из каталога plugins/ через
/// AssemblyLoadContext, поиск плагиновых типов, изоляция ошибок
/// загрузки, версионирование API.
/// </summary>
public sealed class PluginManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "fifm_plugins_" + Guid.NewGuid().ToString("N"));

    /// <summary>Создаёт временный каталог plugins/ с копией плагина-заглушки.</summary>
    private string CreatePluginsDir()
    {
        var plugins = Path.Combine(_root, "plugins");
        Directory.CreateDirectory(plugins);
        File.Copy(TestPluginPath, Path.Combine(plugins, "FiFM.TestPlugin.dll"));
        return plugins;
    }

    /// <summary>Путь к собранной сборке плагина-заглушки (копируется в output тестов).</summary>
    private static string TestPluginPath =>
        Path.Combine(AppContext.BaseDirectory, "FiFM.TestPlugin.dll");

    /// <inheritdoc/>
    public void Dispose()
    {
        // Загруженные сборки держат file-lock до выгрузки контекста —
        // принудительный GC + ретраи удаления (UnauthorizedAccessException
        // на Windows возникает, пока файл ещё отображён в память)
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Thread.Sleep(100);
            }
        }
        // Остаточные файлы не критичны — временный каталог ОС удалит сам
    }

    [Fact]
    public void LoadFromDirectory_FindsAllPluginTypes()
    {
        var dir = CreatePluginsDir();
        using var manager = new PluginManager();
        var plugins = manager.LoadFromDirectory(dir);

        // В сборке два плагина: контент и просмотрщик; NotAPlugin не считается
        Assert.Equal(2, plugins.Count);
        Assert.Contains(plugins, p => p is IContentPlugin);
        Assert.Contains(plugins, p => p is IListerPlugin);
        Assert.DoesNotContain(plugins, p => p.Name == "NotAPlugin");
    }

    [Fact]
    public void LoadFromDirectory_MissingDir_ReturnsEmpty()
    {
        using var manager = new PluginManager();
        var plugins = manager.LoadFromDirectory(Path.Combine(_root, "нет-такого"));
        Assert.Empty(plugins);
    }

    [Fact]
    public void LoadFromDirectory_IgnoresNonDllFiles()
    {
        var dir = CreatePluginsDir();
        File.WriteAllText(Path.Combine(dir, "readme.txt"), "не плагин");
        using var manager = new PluginManager();
        var plugins = manager.LoadFromDirectory(dir);
        Assert.Equal(2, plugins.Count);
    }

    [Fact]
    public void LoadAssembly_BadImage_ThrowsInvalidData()
    {
        Directory.CreateDirectory(_root);
        var dll = Path.Combine(_root, "broken.dll");
        File.WriteAllBytes(dll, [1, 2, 3, 4, 5]);
        using var manager = new PluginManager();
        Assert.Throws<InvalidDataException>(() => manager.LoadAssembly(dll));
    }

    [Fact]
    public void LoadAssembly_NoPlugins_Throws()
    {
        // FiFM.Core сам по себе не содержит плагинов
        using var manager = new PluginManager();
        var corePath = typeof(PluginManager).Assembly.Location;
        Assert.Throws<InvalidDataException>(() => manager.LoadAssembly(corePath));
    }

    [Fact]
    public void LoadFromDirectory_CorruptedAssembly_DoesNotBreakOthers()
    {
        var dir = CreatePluginsDir();
        // Повреждённая сборка рядом с рабочей — менеджер должен загрузить только рабочую
        File.WriteAllBytes(Path.Combine(dir, "broken.dll"), [9, 9, 9]);
        using var manager = new PluginManager();
        var plugins = manager.LoadFromDirectory(dir);
        Assert.Equal(2, plugins.Count);
    }

    [Fact]
    public void PluginInstances_Work()
    {
        var dir = CreatePluginsDir();
        using var manager = new PluginManager();
        var plugins = manager.LoadFromDirectory(dir);

        var content = Assert.Single(plugins.OfType<IContentPlugin>());
        Assert.Equal("Тест-колонка", content.ColumnName);
        var entry = new FileEntry { FullPath = "/x/a.txt", Name = "a.txt" };
        Assert.Equal("тест:a.txt", content.GetValue(entry));

        var lister = Assert.Single(plugins.OfType<IListerPlugin>());
        Assert.True(lister.CanShow("/x/log.tlog"));
        Assert.False(lister.CanShow("/x/log.txt"));
        Assert.Equal("lister:log.tlog", lister.Show("/x/log.tlog", 1024));
    }

    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("1.9.3", true)]
    [InlineData("1", true)]
    [InlineData("2.0.0", false)]
    [InlineData("0.9", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    public void IsVersionCompatible_MajorMatches(string version, bool expected)
    {
        Assert.Equal(expected, PluginManager.IsVersionCompatible(version));
    }

    [Fact]
    public void Describe_ListsPlugins()
    {
        var dir = CreatePluginsDir();
        using var manager = new PluginManager();
        manager.LoadFromDirectory(dir);
        var info = manager.Describe();

        Assert.Equal(2, info.Count);
        Assert.All(info, i => Assert.Equal("1.0.0", i.Version));
        Assert.Contains(info, i => i.Name == "TestContent");
        Assert.Contains(info, i => i.Name == "TestLister");
    }
}