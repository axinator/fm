using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты конфигурации приложения (JSON-хранилище, диалог F9).</summary>
public class AppConfigTests : TempDirFixture
{
    private string ConfigPath(string name = "config.json") => Path.Combine(Root, name);

    [Fact]
    public void MissingFile_ReturnsDefaults()
    {
        var store = new JsonConfigStore(ConfigPath());

        var config = store.Load();

        Assert.False(config.ShowHidden);
        Assert.True(config.ConfirmDelete); // подтверждение удаления включено по умолчанию
        Assert.Equal(SortColumn.Name, config.Left.SortColumn);
        Assert.Equal(SortColumn.Name, config.Right.SortColumn);
    }

    [Fact]
    public void SaveAndLoad_RoundTrip()
    {
        var store = new JsonConfigStore(ConfigPath());
        var config = new AppConfig
        {
            ShowHidden = true,
            ConfirmDelete = false,
            Left = new PanelConfig { Path = "C:\\work", SortColumn = SortColumn.Size, SortDescending = true },
            Right = new PanelConfig { Path = "D:\\data", SortColumn = SortColumn.Modified },
        };

        store.Save(config);
        var loaded = store.Load();

        Assert.True(loaded.ShowHidden);
        Assert.False(loaded.ConfirmDelete);
        Assert.Equal("C:\\work", loaded.Left.Path);
        Assert.Equal(SortColumn.Size, loaded.Left.SortColumn);
        Assert.True(loaded.Left.SortDescending);
        Assert.Equal("D:\\data", loaded.Right.Path);
        Assert.Equal(SortColumn.Modified, loaded.Right.SortColumn);
        Assert.False(loaded.Right.SortDescending);
    }

    [Fact]
    public void Save_CreatesDirectoryIfNeeded()
    {
        var path = ConfigPath("sub\\dir\\config.json");
        var store = new JsonConfigStore(path);

        store.Save(new AppConfig());

        Assert.True(File.Exists(path));
    }

    [Fact]
    public void CorruptedFile_ReturnsDefaultsWithoutThrowing()
    {
        var path = ConfigPath();
        File.WriteAllText(path, "{ это не JSON !!!");

        var config = new JsonConfigStore(path).Load();

        Assert.NotNull(config);
        Assert.True(config.ConfirmDelete);
    }

    [Fact]
    public void PartialJson_MissingFieldsUseDefaults()
    {
        var path = ConfigPath();
        File.WriteAllText(path, """{ "ShowHidden": true }""");

        var config = new JsonConfigStore(path).Load();

        Assert.True(config.ShowHidden);
        Assert.True(config.ConfirmDelete);
        Assert.Empty(config.Left.Path);
    }

    [Fact]
    public void EnumIsSerializedAsName_NotNumber()
    {
        var store = new JsonConfigStore(ConfigPath());
        store.Save(new AppConfig { Left = new PanelConfig { SortColumn = SortColumn.Extension } });

        var json = File.ReadAllText(ConfigPath());

        // Читаемый человек конфиг — enum хранится именем, а не числом
        Assert.Contains("\"Extension\"", json);
        Assert.DoesNotContain("\"SortColumn\": 3", json);
    }

    [Fact]
    public void Theme_DefaultsToSystem_AndSurvivesRoundTrip()
    {
        var store = new JsonConfigStore(ConfigPath());
        Assert.Equal(AppTheme.System, store.Load().Theme); // по умолчанию — системная

        store.Save(new AppConfig { Theme = AppTheme.Dark });

        Assert.Equal(AppTheme.Dark, store.Load().Theme);
        Assert.Contains("\"Dark\"", File.ReadAllText(ConfigPath())); // enum — именем
    }

    [Fact]
    public void Clone_IsIndependentCopy()
    {
        var original = new AppConfig { ShowHidden = true, Left = new PanelConfig { Path = "A" } };

        var clone = original.Clone();
        clone.Left.Path = "B";

        Assert.Equal("A", original.Left.Path); // Clone — глубокая копия: панели независимы
        Assert.True(clone.ShowHidden);
    }
}
