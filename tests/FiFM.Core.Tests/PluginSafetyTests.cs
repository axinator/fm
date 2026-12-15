using FiFM.Core.Plugins;

namespace FiFM.Core.Tests;

/// <summary>Тесты устойчивых вызовов плагинов (PLUG-01).</summary>
public sealed class PluginSafetyTests
{
    private sealed class ThrowingLister : IListerPlugin
    {
        public string Name => "throw";
        public string Version => "1.0";
        public string Description => "";
        public IReadOnlyList<string> Extensions => ["*.x"];
        public bool CanShow(string path) => true;
        public string Show(string path, long maxBytes) => throw new InvalidOperationException("сбой плагина");
    }

    private sealed class HangingLister : IListerPlugin
    {
        public string Name => "hang";
        public string Version => "1.0";
        public string Description => "";
        public IReadOnlyList<string> Extensions => ["*.y"];
        public bool CanShow(string path) => true;
        public string Show(string path, long maxBytes)
        {
            Thread.Sleep(5000); // имитация зависшего плагина
            return "поздно";
        }
    }

    private sealed class GoodContent : IContentPlugin
    {
        public string Name => "good";
        public string Version => "1.0";
        public string Description => "";
        public string ColumnName => "Колонка";
        public string GetValue(FileEntry entry) => $"значение:{entry.Name}";
    }

    private sealed class ThrowingContent : IContentPlugin
    {
        public string Name => "bad";
        public string Version => "1.0";
        public string Description => "";
        public string ColumnName => "";
        public string GetValue(FileEntry entry) => throw new Exception("нет данных");
    }

    private static FileEntry Entry(string name = "a.txt") => new()
    {
        FullPath = "/d/" + name,
        Name = name,
    };

    [Fact]
    public void SafeInvoke_Exception_ReturnsFallback()
    {
        var result = PluginSafety.SafeInvoke<int>(() => throw new Exception("сбой"), 42);
        Assert.Equal(42, result);
    }

    [Fact]
    public void SafeInvoke_Success_ReturnsValue()
    {
        var result = PluginSafety.SafeInvoke(() => 42, 0);
        Assert.Equal(42, result);
    }

    [Fact]
    public void SafeInvoke_Timeout_ReturnsFallback()
    {
        var result = PluginSafety.SafeInvoke<string>(() => { Thread.Sleep(500); return "поздно"; }, "запас", timeoutMs: 100);
        Assert.Equal("запас", result);
    }

    [Fact]
    public void ShowSafely_ThrowingPlugin_ReturnsErrorText()
    {
        var text = PluginSafety.ShowSafely(new ThrowingLister(), "/d/a.x", 1024);
        Assert.Contains("throw", text);
    }

    [Fact]
    public void ShowSafely_HangingPlugin_ReturnsErrorText()
    {
        var text = PluginSafety.ShowSafely(new HangingLister(), "/d/a.y", 1024, timeoutMs: 100);
        Assert.Contains("hang", text);
    }

    [Fact]
    public void GetValueSafely_ThrowingPlugin_ReturnsEmpty()
    {
        var value = PluginSafety.GetValueSafely(new ThrowingContent(), Entry());
        Assert.Equal(string.Empty, value);
    }

    [Fact]
    public void GetValueSafely_GoodPlugin_ReturnsValue()
    {
        var value = PluginSafety.GetValueSafely(new GoodContent(), Entry("b.log"));
        Assert.Equal("значение:b.log", value);
    }

    [Fact]
    public void ShowSafely_NullPlugin_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PluginSafety.ShowSafely(null!, "/d/a", 10));
    }
}

/// <summary>Тесты настроек плагинов (PLUG-05).</summary>
public sealed class PluginSettingsStoreTests
{
    [Fact]
    public void Get_Missing_ReturnsNull()
    {
        var config = new AppConfig();
        Assert.Null(PluginSettingsStore.Get(config, "плагин"));
    }

    [Fact]
    public void Set_ThenGet_ReturnsJson()
    {
        var config = new AppConfig();
        PluginSettingsStore.Set(config, "ftp", "{\"timeout\":30}");
        Assert.Equal("{\"timeout\":30}", PluginSettingsStore.Get(config, "ftp"));
    }

    [Fact]
    public void Set_BrokenJson_Throws()
    {
        var config = new AppConfig();
        Assert.Throws<ArgumentException>(() => PluginSettingsStore.Set(config, "ftp", "не json"));
    }

    [Fact]
    public void Remove_Existing_ReturnsTrue()
    {
        var config = new AppConfig();
        PluginSettingsStore.Set(config, "ftp", "{}");
        Assert.True(PluginSettingsStore.Remove(config, "ftp"));
        Assert.Null(PluginSettingsStore.Get(config, "ftp"));
    }

    [Fact]
    public void GetTyped_Deserializes()
    {
        var config = new AppConfig();
        PluginSettingsStore.Set(config, "ftp", "{\"Host\":\"h\"}");
        var value = PluginSettingsStore.GetTyped<FtpSettingsLike>(config, "ftp");
        Assert.NotNull(value);
        Assert.Equal("h", value!.Host);
    }

    [Fact]
    public void Clone_CopiesSettings()
    {
        var config = new AppConfig();
        PluginSettingsStore.Set(config, "ftp", "{}");
        var clone = config.Clone();
        Assert.Equal("{}", PluginSettingsStore.Get(clone, "ftp"));
        PluginSettingsStore.Remove(clone, "ftp");
        Assert.NotNull(PluginSettingsStore.Get(config, "ftp"));
    }

    private sealed class FtpSettingsLike
    {
        public string Host { get; set; } = string.Empty;
    }
}

/// <summary>Тесты проверки версии API плагинов (PLUG-02).</summary>
public sealed class PluginApiVersionTests
{
    [Theory]
    [InlineData("1.0", true)]
    [InlineData("1.9.3", true)]
    [InlineData("2.0", false)]
    [InlineData("0.1", false)]
    [InlineData("abc", false)]
    [InlineData("", false)]
    public void IsVersionCompatible_ChecksMajor(string version, bool expected)
    {
        Assert.Equal(expected, PluginManager.IsVersionCompatible(version));
    }
}
