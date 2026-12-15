using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>SRCH-06 «Дубликаты 2.0»: групповая сводка дубликатов.</summary>
public class DuplicateGroupTests
{
    private static InMemoryFileSystem SeedWithDuplicates()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/d");
        var a = Encoding.UTF8.GetBytes("alpha");
        fs.WriteAllBytes("/d/one.txt", a);
        fs.WriteAllBytes("/d/two.txt", a);   // дубликат one
        fs.WriteAllBytes("/d/three.txt", a); // дубликат one
        fs.WriteAllBytes("/d/other.txt", Encoding.UTF8.GetBytes("beta")); // уникален
        return fs;
    }

    [Fact]
    public void FindDuplicateGroups_ReturnsGroupsWithWastedBytes()
    {
        var fs = SeedWithDuplicates();
        var svc = new AdvancedSearchService(fs);
        var result = svc.FindDuplicateGroups("/d", new AdvancedSearchOptions
        {
            Mode = SearchMode.Duplicates,
            Mask = "*.txt",
            Subdirectories = false,
        });

        Assert.Single(result.Groups);
        var group = result.Groups[0];
        Assert.Equal(3, group.FilePaths.Count);
        Assert.Equal(5 * 2, group.WastedBytes); // 3 файла по 5 байт: 2 копии
        Assert.Equal(10, result.TotalWastedBytes);
    }

    [Fact]
    public void FindDuplicateGroups_HitsCarryGroupId()
    {
        var fs = SeedWithDuplicates();
        var svc = new AdvancedSearchService(fs);
        var result = svc.FindDuplicateGroups("/d", new AdvancedSearchOptions
        {
            Mode = SearchMode.Duplicates,
            Mask = "*.txt",
            Subdirectories = false,
        });

        // 3 дубликата с GroupId=1; unique-файл в результаты не попал
        Assert.Equal(3, result.Hits.Count);
        Assert.All(result.Hits, h => Assert.Equal(1, h.GroupId));
    }

    [Fact]
    public void FindDuplicateGroups_MultipleGroups_NumberedAndSummed()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/m");
        var a = Encoding.UTF8.GetBytes("aaaa");
        var b = Encoding.UTF8.GetBytes("bbbb");
        fs.WriteAllBytes("/m/a1.txt", a);
        fs.WriteAllBytes("/m/a2.txt", a);
        fs.WriteAllBytes("/m/b1.txt", b);
        fs.WriteAllBytes("/m/b2.txt", b);

        var svc = new AdvancedSearchService(fs);
        var result = svc.FindDuplicateGroups("/m", new AdvancedSearchOptions
        {
            Mode = SearchMode.Duplicates,
            Mask = "*.txt",
            Subdirectories = false,
        });

        Assert.Equal(2, result.Groups.Count);
        Assert.Equal(new[] { 1, 2 }, result.Groups.Select(g => g.Number).OrderBy(n => n));
        Assert.Equal(4 * 2, result.TotalWastedBytes); // две группы по 2 копии по 4 байта
    }

    [Fact]
    public void DuplicateGroup_Describe_ContainsNumbers()
    {
        var g = new DuplicateGroup(7, 100, ["a", "b", "c"]);
        var text = g.Describe();
        Assert.Contains("Группа 7", text);
        Assert.Contains("3 файлов", text);
    }
}
