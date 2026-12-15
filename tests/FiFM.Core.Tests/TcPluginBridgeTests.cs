using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты моста к плагинам Total Commander (PLUG-04).</summary>
public sealed class TcPluginBridgeTests
{
    [Fact]
    public void DetectDirectory_NotFound_ReturnsNull()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/other");
        Assert.Null(TcPluginBridge.DetectDirectory(fs));
    }

    [Fact]
    public void DetectDirectory_FindsFirstCommon()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/c/programs/totalcmd");
        Assert.Equal("/c/programs/totalcmd", TcPluginBridge.DetectDirectory(fs));
    }

    [Fact]
    public void ListPlugins_FindsAllTypes()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/c/tc");
        fs.SeedFile("/c/tc/wcx1.wcx", "x");
        fs.SeedFile("/c/tc/lister.wlx", "x");
        fs.SeedFile("/c/tc/content.wdx", "x");
        fs.SeedFile("/c/tc/notes.txt", "x");
        var result = TcPluginBridge.ListPlugins(fs, "/c/tc");
        Assert.Equal(["content.wdx", "lister.wlx", "wcx1.wcx"], result);
    }

    [Fact]
    public void ListPlugins_MissingDir_ReturnsEmpty()
    {
        var fs = new InMemoryFileSystem();
        Assert.Empty(TcPluginBridge.ListPlugins(fs, "/nope"));
    }

    [Fact]
    public void Decision_MentionsManagedPlugins()
    {
        Assert.Contains("managed-плагины", TcPluginBridge.Decision);
    }
}
