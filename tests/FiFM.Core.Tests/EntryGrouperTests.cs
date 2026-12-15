using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты группировки списка (PNL-14).</summary>
public sealed class EntryGrouperTests
{
    private static FileEntry File(string name) => new()
    {
        FullPath = "/work/" + name,
        Name = name,
        IsDirectory = false,
        Size = 10,
    };

    private static FileEntry Dir(string name) => new()
    {
        FullPath = "/work/" + name,
        Name = name,
        IsDirectory = true,
    };

    [Theory]
    [InlineData("архив.zip", "Архивы")]
    [InlineData("фото.JPG", "Изображения")]
    [InlineData("отчёт.docx", "Документы")]
    [InlineData("setup.exe", "Программы")]
    [InlineData("заметка.xyz", "Прочие файлы")]
    public void GroupOf_ByExtension(string name, string expected) =>
        Assert.Equal(expected, EntryGrouper.GroupOf(File(name)));

    [Fact]
    public void GroupOf_Directory_IsCatalogs() =>
        Assert.Equal("Каталоги", EntryGrouper.GroupOf(Dir("папка")));

    [Fact]
    public void GroupOf_NullEntry_Throws() =>
        Assert.Throws<ArgumentNullException>(() => EntryGrouper.GroupOf(null!));

    [Fact]
    public void Group_OrderFollowsGroupHeaders()
    {
        var entries = new[] { File("b.txt"), Dir("папка"), File("a.zip") };
        var groups = EntryGrouper.BuildGroups(entries);
        Assert.Equal(["Каталоги", "Архивы", "Документы"], groups.Select(g => g.Header));
    }

    [Fact]
    public void Group_EmptyGroupsOmitted()
    {
        var entries = new[] { File("only.txt") };
        var groups = EntryGrouper.BuildGroups(entries);
        Assert.Single(groups);
        Assert.Equal("Документы", groups[0].Header);
    }

    [Fact]
    public void Group_SkipsParentEntry()
    {
        var entries = new[] { FileEntry.ParentEntry, File("a.txt") };
        var groups = EntryGrouper.BuildGroups(entries);
        Assert.Single(groups);
        Assert.Single(groups[0].Entries);
    }

    [Fact]
    public void Group_InsideSortedByName()
    {
        var entries = new[] { File("в.log"), File("а.log"), File("б.log") };
        var groups = EntryGrouper.BuildGroups(entries);
        Assert.Equal(["а.log", "б.log", "в.log"], groups[0].Entries.Select(e => e.Name));
    }

    [Fact]
    public void Group_Descending_ReverseOrder()
    {
        var entries = new[] { File("а.log"), File("б.log") };
        var groups = EntryGrouper.BuildGroups(entries, SortColumn.Name, SortDirection.Descending);
        Assert.Equal(["б.log", "а.log"], groups[0].Entries.Select(e => e.Name));
    }

    [Fact]
    public void Group_EmptyInput_ReturnsEmpty() =>
        Assert.Empty(EntryGrouper.BuildGroups([]));

    [Fact]
    public void Group_NullInput_Throws() =>
        Assert.Throws<ArgumentNullException>(() => EntryGrouper.BuildGroups(null!));

    [Fact]
    public void GroupByCaseInsensitive_SameGroup()
    {
        var groups = EntryGrouper.BuildGroups([File("photo.PNG"), File("scan.jpg")]);
        Assert.Single(groups);
        Assert.Equal("Изображения", groups[0].Header);
    }
}