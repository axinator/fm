using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты колонок per-folder и контент-плагинов (PNL-07).</summary>
public sealed class ColumnPresetStoreTests
{
    private static ColumnModel Col(ColumnKind kind, string title) =>
        new() { Kind = kind, Title = title, Width = 100 };

    [Fact]
    public void SetAndGet_Roundtrip()
    {
        var store = new ColumnPresetStore();
        store.Set("/work/docs", [Col(ColumnKind.Name, "Имя"), Col(ColumnKind.Extension, "Расширение")]);
        var columns = store.Get("/work/docs");
        Assert.NotNull(columns);
        Assert.Equal(2, columns!.Count);
        Assert.Equal("Расширение", columns[1].Title);
    }

    [Fact]
    public void Get_TrailingSeparatorsNormalized()
    {
        var store = new ColumnPresetStore();
        store.Set("/work/docs", [Col(ColumnKind.Name, "Имя")]);
        Assert.NotNull(store.Get("/work/docs/"));
        Assert.NotNull(store.Get("/work\\docs"));
    }

    [Fact]
    public void Set_DoesNotAliasOriginalList()
    {
        var store = new ColumnPresetStore();
        var columns = new List<ColumnModel> { Col(ColumnKind.Name, "Имя") };
        store.Set("/work", columns);
        columns[0].Title = "Изменено";
        Assert.Equal("Имя", store.Get("/work")![0].Title);
    }

    [Fact]
    public void Remove_DeletesPreset()
    {
        var store = new ColumnPresetStore();
        store.Set("/work", [Col(ColumnKind.Name, "Имя")]);
        Assert.True(store.Remove("/work"));
        Assert.Null(store.Get("/work"));
        Assert.False(store.Remove("/work"));
    }

    [Fact]
    public void Resolve_PresetOverridesDefault()
    {
        var store = new ColumnPresetStore();
        store.Set("/work", [Col(ColumnKind.Name, "Имя")]);
        var fallback = new List<ColumnModel> { Col(ColumnKind.Size, "Размер") };
        var resolved = store.Resolve("/work", fallback);
        Assert.Single(resolved);
        Assert.Equal(ColumnKind.Name, resolved[0].Kind);
    }

    [Fact]
    public void Resolve_NoPreset_FallsBackToDefault()
    {
        var store = new ColumnPresetStore();
        var fallback = new List<ColumnModel> { Col(ColumnKind.Size, "Размер") };
        var resolved = store.Resolve("/empty", fallback);
        Assert.Single(resolved);
        Assert.Equal(ColumnKind.Size, resolved[0].Kind);
    }

    [Fact]
    public void ToJsonFromJson_Roundtrip()
    {
        var store = new ColumnPresetStore();
        store.Set("/work/a", [Col(ColumnKind.Name, "Имя"), Col(ColumnKind.Attributes, "Атрибуты")]);
        store.Set("/work/b", [Col(ColumnKind.Size, "Размер")]);
        var json = store.ToJson();

        var restored = new ColumnPresetStore();
        restored.FromJson(json);
        Assert.Equal(2, restored.Count);
        Assert.Equal("Атрибуты", restored.Get("/work/a")![1].Title);
        Assert.Equal("/work/b", restored.Paths.Last());
    }

    [Fact]
    public void FromJson_BrokenJson_Ignored()
    {
        var store = new ColumnPresetStore();
        store.FromJson("{ не json");
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void FromJson_EmptyJson_EmptyStore()
    {
        var store = new ColumnPresetStore();
        store.FromJson(string.Empty);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void NormalizePath_Blank_Throws() =>
        Assert.Throws<ArgumentException>(() => ColumnPresetStore.NormalizePath(" "));

    [Fact]
    public void ExtensionPlugin_ReturnsExtensionOrDash()
    {
        var plugin = new ExtensionColumnPlugin();
        Assert.True(plugin.TryGetValue(new FileEntry { FullPath = "/a.txt", Name = "a.txt" }, out var value));
        Assert.Equal(".txt", value);
        plugin.TryGetValue(new FileEntry { FullPath = "/LICENSE", Name = "LICENSE" }, out value);
        Assert.Equal("—", value);
    }

    [Fact]
    public void AttributesPlugin_ListsFlags()
    {
        var plugin = new AttributesColumnPlugin();
        var hidden = new FileEntry { FullPath = "/a", Name = "a", Attributes = FileAttributes.Hidden | FileAttributes.ReadOnly };
        Assert.True(plugin.TryGetValue(hidden, out var value));
        Assert.Contains("скрытый", value);
        Assert.Contains("RO", value);
        var normal = new FileEntry { FullPath = "/b", Name = "b" };
        plugin.TryGetValue(normal, out value);
        Assert.Equal("—", value);
    }

    [Fact]
    public void Config_PreservesColumnPresetsJson()
    {
        var config = new AppConfig { ColumnPresetsJson = "{\"x\":1}" };
        var clone = config.Clone();
        Assert.Equal("{\"x\":1}", clone.ColumnPresetsJson);
    }
}