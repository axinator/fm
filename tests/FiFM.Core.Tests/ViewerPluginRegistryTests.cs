using FiFM.Core;
using FiFM.Core.Plugins;

namespace FiFM.Core.Tests;

/// <summary>Тесты реестра плагинов просмотра (VIEW-09).</summary>
public class ViewerPluginRegistryTests
{
    private static IListerPlugin Make(string name, params string[] masks) => new TestPlugin(name, masks);

    [Fact]
    public void Register_Count()
    {
        var r = new ViewerPluginRegistry();
        Assert.Equal(0, r.Count);
        r.Register(Make("A", "*.log"));
        r.Register(Make("B", "*.dump"));
        Assert.Equal(2, r.Count);
    }

    [Fact]
    public void Register_DuplicateName_Ignored()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("A", "*.log"));
        r.Register(Make("A", "*.dump")); // дубликат имени — игнорируется
        Assert.Equal(1, r.Count);
        Assert.Null(r.Resolve("file.dump")); // маска дубликата не применилась
    }

    [Fact]
    public void Resolve_MatchByMask()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("Log", "*.log"));
        Assert.NotNull(r.Resolve("some/file.log"));
        Assert.Equal("Log", r.Resolve("some/file.log")!.Name);
    }

    [Fact]
    public void Resolve_NoMatch_Null()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("Log", "*.log"));
        Assert.Null(r.Resolve("file.txt"));
    }

    [Fact]
    public void Resolve_CaseInsensitive()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("Log", "*.LOG"));
        Assert.NotNull(r.Resolve("file.log"));
    }

    [Fact]
    public void Resolve_MaskWithoutStar_ExactName()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("Exact", "makefile"));
        Assert.NotNull(r.Resolve("dir/makefile"));
        Assert.Null(r.Resolve("dir/makefile.bak"));
    }

    [Fact]
    public void CanShowAny()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("Log", "*.log"));
        Assert.True(r.CanShowAny("a.log"));
        Assert.False(r.CanShowAny("a.txt"));
    }

    [Fact]
    public void FirstRegisteredWins()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("First", "*.data"));
        r.Register(Make("Second", "*.data"));
        Assert.Equal("First", r.Resolve("x.data")!.Name);
    }

    [Fact]
    public void ShowSafely_UsesRegistryResult()
    {
        var r = new ViewerPluginRegistry();
        r.Register(Make("Log", "*.log"));
        var plugin = r.Resolve("file.log")!;
        var text = PluginSafety.ShowSafely(plugin, "file.log", 1024);
        Assert.Contains("log:", text);
    }

    [Fact]
    public void Register_Null_Throws()
    {
        var r = new ViewerPluginRegistry();
        Assert.Throws<ArgumentNullException>(() => r.Register(null!));
    }

    [Fact]
    public void Resolve_EmptyPath_Throws()
    {
        var r = new ViewerPluginRegistry();
        Assert.Throws<ArgumentException>(() => r.Resolve(""));
    }

    private sealed class TestPlugin(string name, string[] masks) : IListerPlugin
    {
        public string Name { get; } = name;
        public string Version => "1.0";
        public string Description => "тест";
        public IReadOnlyList<string> Extensions => masks;
        public bool CanShow(string path) => true;
        public string Show(string path, long maxBytes) => $"log: {path}";
    }
}