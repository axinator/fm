using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты поиска по метаданным (SRCH-04): фильтры по дате изменения
/// и атрибуту в <see cref="AdvancedSearchOptions"/>.
/// </summary>
public sealed class SearchMetadataTests : TempDirFixture
{
    private static readonly AdvancedSearchService Service = new(new RealFileSystem());

    [Fact]
    public void SearchByName_ModifiedAfter_FiltersOldFiles()
    {
        var root = MakeDir("root");
        var old = MakeFile(Path.Combine("root", "old.txt"), "1");
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        var fresh = MakeFile(Path.Combine("root", "fresh.txt"), "2");

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = "*.txt",
            ModifiedAfter = DateTimeOffset.UtcNow.AddDays(-7),
        });

        Assert.Single(result.Hits);
        Assert.Equal("fresh.txt", result.Hits[0].Entry.Name);
    }

    [Fact]
    public void SearchByName_ModifiedBefore_FiltersNewFiles()
    {
        var root = MakeDir("root");
        var old = MakeFile(Path.Combine("root", "old.txt"), "1");
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        MakeFile(Path.Combine("root", "fresh.txt"), "2");

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = "*.txt",
            ModifiedBefore = DateTimeOffset.UtcNow.AddDays(-7),
        });

        Assert.Single(result.Hits);
        Assert.Equal("old.txt", result.Hits[0].Entry.Name);
    }

    [Fact]
    public void SearchByName_DateRange_KeepsOnlyInRange()
    {
        var root = MakeDir("root");
        var old = MakeFile(Path.Combine("root", "old.txt"));
        File.SetLastWriteTime(old, DateTime.Now.AddDays(-30));
        var mid = MakeFile(Path.Combine("root", "mid.txt"));
        File.SetLastWriteTime(mid, DateTime.Now.AddDays(-10));
        MakeFile(Path.Combine("root", "fresh.txt"));

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = "*.txt",
            ModifiedAfter = DateTimeOffset.UtcNow.AddDays(-15),
            ModifiedBefore = DateTimeOffset.UtcNow.AddDays(-5),
        });

        Assert.Single(result.Hits);
        Assert.Equal("mid.txt", result.Hits[0].Entry.Name);
    }

    [Fact]
    public void SearchByName_AttributeFilter_KeepsMatchingAttribute()
    {
        var root = MakeDir("root");
        var ro = MakeFile(Path.Combine("root", "readonly.txt"));
        File.SetAttributes(ro, File.GetAttributes(ro) | FileAttributes.ReadOnly);
        MakeFile(Path.Combine("root", "normal.txt"));

        var result = Service.Search(root, new AdvancedSearchOptions
        {
            Mask = "*.txt",
            Attribute = FileAttributes.ReadOnly,
        });

        try
        {
            Assert.Single(result.Hits);
            Assert.Equal("readonly.txt", result.Hits[0].Entry.Name);
        }
        finally
        {
            File.SetAttributes(ro, File.GetAttributes(ro) & ~FileAttributes.ReadOnly);
        }
    }

    [Fact]
    public void SearchByName_NoMetadataFilters_ReturnsAll()
    {
        var root = MakeDir("root");
        MakeFile(Path.Combine("root", "a.txt"));
        MakeFile(Path.Combine("root", "b.txt"));

        var result = Service.Search(root, new AdvancedSearchOptions { Mask = "*.txt" });

        Assert.Equal(2, result.Hits.Count);
    }
}
