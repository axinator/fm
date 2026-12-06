using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сортировки записей: каталоги всегда первыми,
/// сортировка по имени/размеру/дате/расширению в обе стороны.
/// </summary>
public class EntrySorterTests
{
    private static FileEntry Dir(string name) => new() { FullPath = name, Name = name, IsDirectory = true };
    private static FileEntry File(string name, long size = 0, string ext = ".txt") =>
        new() { FullPath = name, Name = name + ext, IsDirectory = false, Size = size };

    /// <summary>По возрастанию имени: каталоги первыми, файлы по алфавиту.</summary>
    [Fact]
    public void Sort_NameAscending_DirsFirst()
    {
        var result = EntrySorter.Sort(
            [File("b"), Dir("zdir"), File("a"), Dir("adir")],
            SortColumn.Name, SortDirection.Ascending);

        Assert.Equal(["adir", "zdir", "a.txt", "b.txt"], result.Select(e => e.Name));
    }

    /// <summary>По убыванию имени: каталоги всё равно первыми.</summary>
    [Fact]
    public void Sort_NameDescending_DirsFirst()
    {
        var result = EntrySorter.Sort(
            [File("a"), Dir("zdir"), File("b"), Dir("adir")],
            SortColumn.Name, SortDirection.Descending);

        Assert.Equal(["zdir", "adir", "b.txt", "a.txt"], result.Select(e => e.Name));
    }

    /// <summary>Сортировка по размеру: от меньшего к большему.</summary>
    [Fact]
    public void Sort_SizeAscending()
    {
        var result = EntrySorter.Sort(
            [File("big", 100), File("small", 1)],
            SortColumn.Size, SortDirection.Ascending);
        Assert.Equal(["small.txt", "big.txt"], result.Select(e => e.Name));
    }

    /// <summary>Сортировка по размеру: от большего к меньшему.</summary>
    [Fact]
    public void Sort_SizeDescending()
    {
        var result = EntrySorter.Sort(
            [File("small", 1), File("big", 100)],
            SortColumn.Size, SortDirection.Descending);
        Assert.Equal(["big.txt", "small.txt"], result.Select(e => e.Name));
    }

    /// <summary>Сортировка по дате изменения.</summary>
    [Fact]
    public void Sort_ByModified()
    {
        var older = new FileEntry { FullPath = "old", Name = "old.txt", Modified = new DateTime(2020, 1, 1) };
        var newer = new FileEntry { FullPath = "new", Name = "new.txt", Modified = new DateTime(2024, 1, 1) };

        var asc = EntrySorter.Sort([newer, older], SortColumn.Modified, SortDirection.Ascending);
        Assert.Equal("old.txt", asc[0].Name);

        var desc = EntrySorter.Sort([older, newer], SortColumn.Modified, SortDirection.Descending);
        Assert.Equal("new.txt", desc[0].Name);
    }

    /// <summary>Сортировка по расширению.</summary>
    [Fact]
    public void Sort_ByExtension()
    {
        var a = new FileEntry { FullPath = "a.log", Name = "a.log" };
        var b = new FileEntry { FullPath = "b.txt", Name = "b.txt" };

        var asc = EntrySorter.Sort([b, a], SortColumn.Extension, SortDirection.Ascending);
        Assert.Equal(["a.log", "b.txt"], asc.Select(e => e.Name));
    }

    /// <summary>Пустой список сортируется без ошибок.</summary>
    [Fact]
    public void Sort_Empty_List()
    {
        var result = EntrySorter.Sort([], SortColumn.Name, SortDirection.Ascending);
        Assert.Empty(result);
    }
}

/// <summary>
/// Тесты модели FileEntry: форматирование размера, признаки скрытости.
/// </summary>
public class FileEntryTests
{
    /// <summary>FormatSize корректно форматирует байты, килобайты и мегабайты.</summary>
    [Theory]
    [InlineData(0, "0 Б")]
    [InlineData(512, "512 Б")]
    [InlineData(1024, "1.0 КБ")]
    [InlineData(1536, "1.5 КБ")]
    [InlineData(1048576, "1.0 МБ")]
    [InlineData(1073741824, "1.0 ГБ")]
    public void FormatSize_Units(long input, string expected)
    {
        // FormatSize использует инварианную culture-зависимую строку —
        // сравнение с точной ожидаемой строкой
        Assert.Equal(expected, FileEntry.FormatSize(input));
    }

    /// <summary>SizeText каталога — «&lt;DIR&gt;».</summary>
    [Fact]
    public void SizeText_Directory()
    {
        var dir = new FileEntry { FullPath = "d", Name = "d", IsDirectory = true };
        Assert.Equal("<DIR>", dir.SizeText);
    }

    /// <summary>IsHidden определяется по атрибуту Hidden.</summary>
    [Fact]
    public void IsHidden_ByAttribute()
    {
        var hidden = new FileEntry { FullPath = "h", Name = "h", Attributes = FileAttributes.Hidden };
        var normal = new FileEntry { FullPath = "n", Name = "n" };
        Assert.True(hidden.IsHidden);
        Assert.False(normal.IsHidden);
    }

    /// <summary>Icon: папка и файл имеют разные иконки.</summary>
    [Fact]
    public void Icon_DiffersForDirAndFile()
    {
        var dir = new FileEntry { FullPath = "d", Name = "d", IsDirectory = true };
        var file = new FileEntry { FullPath = "f", Name = "f" };
        Assert.NotEqual(dir.Icon, file.Icon);
    }
}
