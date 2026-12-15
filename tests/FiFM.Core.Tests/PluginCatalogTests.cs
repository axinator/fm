using FiFM.Core;
namespace FiFM.Core.Tests;

/// <summary>Тесты каталога и установки плагинов (PLUG-03).</summary>
public sealed class PluginCatalogTests : TempDirFixture
{
    private PluginCatalogService NewCatalog() => new(Fs, Root);

    private void SeedPlugin(string name, string content = "dll")
    {
        MakeFile(name + ".dll", content);
    }

    [Fact]
    public void ListActive_EmptyCatalog_ReturnsEmpty()
    {
        Assert.Empty(NewCatalog().ListActive());
    }

    [Fact]
    public void Install_CopiesDll_ToPluginsDir()
    {
        SeedPlugin("alpha");
        var catalog = NewCatalog();
        Assert.True(catalog.Install(Path.Combine(Root, "alpha.dll")));
        Assert.Equal(["alpha.dll"], catalog.ListActive());
    }

    [Fact]
    public void Install_NonDll_ReturnsFalse()
    {
        MakeFile("note.txt");
        var catalog = NewCatalog();
        Assert.False(catalog.Install(Path.Combine(Root, "note.txt")));
    }

    [Fact]
    public void Install_MissingFile_ReturnsFalse()
    {
        Assert.False(NewCatalog().Install(Path.Combine(Root, "nope.dll")));
    }

    [Fact]
    public void Install_Overwrites_ExistingPlugin()
    {
        var catalog = NewCatalog();
        SeedPlugin("alpha", "v1");
        catalog.Install(Path.Combine(Root, "alpha.dll"));
        File.WriteAllText(Path.Combine(Root, "alpha.dll"), "v2");
        catalog.Install(Path.Combine(Root, "alpha.dll"));
        var installed = File.ReadAllText(Path.Combine(catalog.PluginsDir, "alpha.dll"));
        Assert.Equal("v2", installed);
    }

    [Fact]
    public void Disable_MovesToDisabledDir()
    {
        var catalog = NewCatalog();
        SeedPlugin("beta");
        catalog.Install(Path.Combine(Root, "beta.dll"));
        Assert.True(catalog.Disable("beta.dll"));
        Assert.Empty(catalog.ListActive());
        Assert.Equal(["beta.dll"], catalog.ListDisabled());
    }

    [Fact]
    public void Enable_MovesBack()
    {
        var catalog = NewCatalog();
        SeedPlugin("gamma");
        catalog.Install(Path.Combine(Root, "gamma.dll"));
        catalog.Disable("gamma.dll");
        Assert.True(catalog.Enable("gamma.dll"));
        Assert.Equal(["gamma.dll"], catalog.ListActive());
        Assert.Empty(catalog.ListDisabled());
    }

    [Fact]
    public void Disable_Missing_ReturnsFalse()
    {
        Assert.False(NewCatalog().Disable("x.dll"));
    }

    [Fact]
    public void Uninstall_RemovesFromBothDirs()
    {
        var catalog = NewCatalog();
        SeedPlugin("delta");
        catalog.Install(Path.Combine(Root, "delta.dll"));
        Assert.True(catalog.Uninstall("delta.dll"));
        Assert.Empty(catalog.ListActive());
        Assert.False(catalog.Uninstall("delta.dll"));
    }

    [Fact]
    public void ListActive_IgnoresNonDllAndDirs()
    {
        var catalog = NewCatalog();
        Directory.CreateDirectory(Path.Combine(catalog.PluginsDir, "sub"));
        File.WriteAllText(Path.Combine(catalog.PluginsDir, "readme.txt"), "x");
        SeedPlugin("only");
        catalog.Install(Path.Combine(Root, "only.dll"));
        Assert.Equal(["only.dll"], catalog.ListActive());
    }
}
