using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты меток и рейтинга файлов (PNL-08).</summary>
public sealed class TagServiceTests
{
    [Fact]
    public void Set_Get_RoundTrip()
    {
        var service = new TagService();
        service.Set("/w/а.txt", 3, ["работа", "Срочно"]);
        var tag = service.Get("/w/а.txt");
        Assert.NotNull(tag);
        Assert.Equal(3, tag.Rating);
        Assert.Equal(["работа", "срочно"], tag.Tags); // теги нормализуются в нижний регистр
    }

    [Fact]
    public void Set_EmptyTagsZeroRating_Removes()
    {
        var service = new TagService();
        service.Set("/w/а.txt", 2, ["x"]);
        service.Set("/w/а.txt", 0, []);
        Assert.Null(service.Get("/w/а.txt"));
    }

    [Fact]
    public void Display_StarsAndTags()
    {
        var service = new TagService();
        service.Set("/w/а.txt", 3, ["работа"]);
        Assert.Equal("★★★☆☆ [работа]", service.Get("/w/а.txt")!.Display);
        service.Set("/w/б.txt", 1, null);
        Assert.Equal("★☆☆☆☆", service.Get("/w/б.txt")!.Display);
    }

    [Fact]
    public void Set_TooManyTags_Truncated()
    {
        var service = new TagService();
        var many = Enumerable.Range(1, 20).Select(i => "тег" + i).ToArray();
        service.Set("/w/а.txt", 1, many);
        Assert.Equal(TagService.MaxTagsPerFile, service.Get("/w/а.txt")!.Tags.Count);
    }

    [Fact]
    public void Set_InvalidRating_Throws()
    {
        var service = new TagService();
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Set("/w/а.txt", 6, null));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Set("/w/а.txt", -1, null));
        Assert.Throws<ArgumentException>(() => service.Set("", 1, null));
    }

    [Fact]
    public void Remove_ExistingAndMissing()
    {
        var service = new TagService();
        service.Set("/w/а.txt", 1, null);
        Assert.True(service.Remove("/w/а.txt"));
        Assert.False(service.Remove("/w/а.txt"));
    }

    [Fact]
    public void Filter_ByRatingAndTags()
    {
        var service = new TagService();
        service.Set("/w/а.txt", 5, ["работа", "важное"]);
        service.Set("/w/б.txt", 2, ["личное"]);
        service.Set("/w/в.txt", 4, ["работа"]);
        var paths = new[] { "/w/а.txt", "/w/б.txt", "/w/в.txt", "/w/г.txt" };

        Assert.Equal(["/w/а.txt", "/w/в.txt"], service.Filter(paths, minRating: 3));
        Assert.Equal(["/w/а.txt"], service.Filter(paths, minRating: 0, ["Работа", "важное"]));
        Assert.Equal(["/w/а.txt", "/w/в.txt"], service.Filter(paths, minRating: 3, ["работа"]));
        Assert.Empty(service.Filter(paths, minRating: 5, ["личное"]));
    }

    [Fact]
    public void Json_RoundTrip()
    {
        var service = new TagService();
        service.Set("/w/а.txt", 4, ["x", "y"]);
        var restored = TagService.FromJson(service.ToJson());
        var tag = restored.Get("/w/а.txt");
        Assert.NotNull(tag);
        Assert.Equal(4, tag.Rating);
        Assert.Equal(["x", "y"], tag.Tags);
    }

    [Fact]
    public void FromJson_Empty_ProducesEmptyService()
    {
        Assert.Empty(TagService.FromJson("").All);
        Assert.Empty(TagService.FromJson(null!).All);
    }
}