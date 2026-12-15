using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты профилей синхронизации и экспорта отчётов (SYNC-03).</summary>
public class SyncProfileTests
{
    private static SyncProfile Profile(string name = "Docs") => new()
    {
        Name = name,
        LeftPath = "/left/docs",
        RightPath = "/right/docs",
        DirectionIndex = 3,
        CompareContent = true,
    };

    [Fact]
    public void Add_ValidProfile_Succeeds()
    {
        var store = new SyncProfileStore();

        var result = store.Add(Profile());

        Assert.True(result.Succeeded);
        Assert.Single(store.Profiles);
    }

    [Fact]
    public void Add_EmptyName_Fails()
    {
        var store = new SyncProfileStore();

        var result = store.Add(Profile(" "));

        Assert.False(result.Succeeded);
        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void Add_DuplicateName_Fails()
    {
        var store = new SyncProfileStore();
        store.Add(Profile());

        var result = store.Add(Profile());

        Assert.False(result.Succeeded);
        Assert.Single(store.Profiles);
    }

    [Fact]
    public void Update_ExistingProfile_ReplacesFields()
    {
        var store = new SyncProfileStore();
        store.Add(Profile());
        var updated = Profile();
        updated.LeftPath = "/new/left";

        var result = store.Update(updated);

        Assert.True(result.Succeeded);
        Assert.Equal("/new/left", store.Profiles[0].LeftPath);
    }

    [Fact]
    public void Update_UnknownName_Fails()
    {
        var store = new SyncProfileStore();

        var result = store.Update(Profile());

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void Remove_ExistingProfile_Deletes()
    {
        var store = new SyncProfileStore();
        store.Add(Profile());

        var result = store.Remove("Docs");

        Assert.True(result.Succeeded);
        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void Remove_UnknownName_Fails()
    {
        var store = new SyncProfileStore();

        var result = store.Remove("Нет");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void SaveAndLoad_RoundTrip_PreservesFields()
    {
        var store = new SyncProfileStore();
        store.Add(Profile());
        var json = store.SaveToJson();

        var loaded = new SyncProfileStore();
        loaded.LoadFromJson(json);

        var profile = Assert.Single(loaded.Profiles);
        Assert.Equal("Docs", profile.Name);
        Assert.Equal("/left/docs", profile.LeftPath);
        Assert.Equal("/right/docs", profile.RightPath);
        Assert.Equal(3, profile.DirectionIndex);
        Assert.True(profile.CompareContent);
    }

    [Fact]
    public void Load_BrokenJson_IgnoredEmptyList()
    {
        var store = new SyncProfileStore();
        store.Add(Profile());

        store.LoadFromJson("{ это не JSON");

        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void ToDirection_MapsIndexToDirection()
    {
        Assert.Equal(SyncDirection.LeftToRight, new SyncProfile { DirectionIndex = 0 }.ToDirection());
        Assert.Equal(SyncDirection.RightToLeft, new SyncProfile { DirectionIndex = 1 }.ToDirection());
        Assert.Equal(SyncDirection.Both, new SyncProfile { DirectionIndex = 2 }.ToDirection());
        Assert.Equal(SyncDirection.MirrorLeftToRight, new SyncProfile { DirectionIndex = 3 }.ToDirection());
        Assert.Equal(SyncDirection.MirrorRightToLeft, new SyncProfile { DirectionIndex = 4 }.ToDirection());
        // Неизвестный индекс — безопасный дефолт
        Assert.Equal(SyncDirection.LeftToRight, new SyncProfile { DirectionIndex = 99 }.ToDirection());
    }

    [Fact]
    public void ExportReport_IncludesAllItemsAndSummary()
    {
        var items = new List<SyncDiffItem>
        {
            new() { RelativePath = "a.txt", State = SyncItemState.OnlyLeft },
            new() { RelativePath = "b.txt", State = SyncItemState.OnlyRight },
            new() { RelativePath = "c.txt", State = SyncItemState.Differs },
            new() { RelativePath = "d.txt", State = SyncItemState.Identical },
        };

        var text = SyncProfileStore.ExportReport(items, "/left", "/right", "Отчёт");

        Assert.Contains("a.txt", text);
        Assert.Contains("[только слева]", text);
        Assert.Contains("[только справа]", text);
        Assert.Contains("[отличается]", text);
        Assert.Contains("[идентичен]", text);
        Assert.Contains("Всего элементов: 4", text);
        Assert.Contains("Только слева: 1", text);
        Assert.Contains("Отличаются: 1", text);
        Assert.Contains("Левый каталог:  /left", text);
    }
}