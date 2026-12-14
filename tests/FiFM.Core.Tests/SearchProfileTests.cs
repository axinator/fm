using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сохранения профилей поиска и экспорта отчётов (SRCH-02).
/// </summary>
public sealed class SearchProfileTests : TempDirFixture
{
    private static AdvancedSearchHit Hit(string path, string? info) => new(
        FullPath: path,
        Entry: new FileEntry { FullPath = path, Name = System.IO.Path.GetFileName(path) },
        Directory: System.IO.Path.GetDirectoryName(path) ?? "",
        MatchInfo: info);

    [Fact]
    public void Add_NewProfile_Succeeds()
    {
        var store = new SearchProfileStore();
        var result = store.Add(new SearchProfile { Name = "Мой поиск", Mask = "*.txt" });

        Assert.True(result.Succeeded);
        Assert.Single(store.Profiles);
    }

    [Fact]
    public void Add_DuplicateName_Fails()
    {
        var store = new SearchProfileStore();
        store.Add(new SearchProfile { Name = "Поиск", Mask = "*.txt" });

        var result = store.Add(new SearchProfile { Name = "поиск", Mask = "*.doc" });

        Assert.False(result.Succeeded);
        Assert.Single(store.Profiles);
        Assert.Contains("уже существует", result.Errors[0]);
    }

    [Fact]
    public void Add_EmptyName_Fails()
    {
        var store = new SearchProfileStore();
        var result = store.Add(new SearchProfile { Name = "  ", Mask = "*.txt" });

        Assert.False(result.Succeeded);
        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void Update_ExistingProfile_ReplacesFields()
    {
        var store = new SearchProfileStore();
        store.Add(new SearchProfile { Name = "Поиск", Mask = "*.txt" });

        var result = store.Update(new SearchProfile { Name = "Поиск", Mask = "*.doc", Subdirectories = false });

        Assert.True(result.Succeeded);
        Assert.Equal("*.doc", store.Profiles[0].Mask);
        Assert.False(store.Profiles[0].Subdirectories);
    }

    [Fact]
    public void Update_MissingProfile_Fails()
    {
        var store = new SearchProfileStore();
        var result = store.Update(new SearchProfile { Name = "Нет такого" });

        Assert.False(result.Succeeded);
        Assert.Contains("не найден", result.Errors[0]);
    }

    [Fact]
    public void Remove_ExistingProfile_Succeeds()
    {
        var store = new SearchProfileStore();
        store.Add(new SearchProfile { Name = "Поиск" });

        var result = store.Remove("Поиск");

        Assert.True(result.Succeeded);
        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void Remove_MissingProfile_Fails()
    {
        var store = new SearchProfileStore();
        var result = store.Remove("Призрак");

        Assert.False(result.Succeeded);
    }

    [Fact]
    public void JsonRoundtrip_PreservesProfiles()
    {
        var store = new SearchProfileStore();
        store.Add(new SearchProfile
        {
            Name = "Логи",
            Root = "/var/log",
            Mode = SearchMode.ByContent,
            Mask = "*.log",
            ContentText = "error",
            CaseSensitive = true,
            EncodingName = "utf-8",
            MinSize = 1024,
        });

        var json = store.SaveToJson();
        var restored = new SearchProfileStore();
        restored.LoadFromJson(json);

        var p = Assert.Single(restored.Profiles);
        Assert.Equal("Логи", p.Name);
        Assert.Equal("/var/log", p.Root);
        Assert.Equal(SearchMode.ByContent, p.Mode);
        Assert.Equal("error", p.ContentText);
        Assert.True(p.CaseSensitive);
        Assert.Equal("utf-8", p.EncodingName);
        Assert.Equal(1024, p.MinSize);
    }

    [Fact]
    public void LoadFromJson_CorruptData_StartsEmpty()
    {
        var store = new SearchProfileStore();
        store.Add(new SearchProfile { Name = "Нормальный" });

        store.LoadFromJson("{ не json ???");

        Assert.Empty(store.Profiles);
    }

    [Fact]
    public void FromOptions_Roundtrip_PreservesSettings()
    {
        var options = new AdvancedSearchOptions
        {
            Mode = SearchMode.ByName,
            Mask = "*.cs",
            UseRegex = false,
            Subdirectories = true,
            ShowHidden = false,
            MinSize = 512,
            CaseSensitive = true,
        };

        var profile = SearchProfile.FromOptions("Код", "G:\\dev", options);
        var restored = profile.ToOptions();

        Assert.Equal(SearchMode.ByName, restored.Mode);
        Assert.Equal("*.cs", restored.Mask);
        Assert.True(restored.Subdirectories);
        Assert.Equal(512, restored.MinSize);
        Assert.True(restored.CaseSensitive);
        Assert.Null(restored.Encoding);
    }

    [Fact]
    public void ToOptions_UnknownEncoding_UsesAuto()
    {
        var profile = new SearchProfile { EncodingName = "no-such-encoding" };
        var options = profile.ToOptions();

        Assert.Null(options.Encoding);
    }

    [Fact]
    public void ExportReport_ContainsHitsAndSummary()
    {
        var hits = new List<AdvancedSearchHit>
        {
            Hit("C:\\a.txt", "найдено 2 совпадения"),
            Hit("C:\\b.txt", (string?)null),
        };

        var report = SearchProfileStore.ExportReport(hits, "Заголовок");

        Assert.Contains("Заголовок", report);
        Assert.Contains("C:\\a.txt", report);
        Assert.Contains("[найдено 2 совпадения]", report);
        Assert.Contains("C:\\b.txt", report);
        Assert.Contains("Всего найдено: 2", report);
    }

    [Fact]
    public void Clone_IsIndependent()
    {
        var original = new SearchProfile { Name = "Исходный", Mask = "*.txt" };
        var clone = original.Clone();
        clone.Mask = "*.doc";

        Assert.Equal("*.txt", original.Mask);
        Assert.Equal("*.doc", clone.Mask);
    }
}
