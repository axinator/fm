using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты раскладки столбцов (Этап 15): порядок, видимость, дубликаты.</summary>
public class ColumnLayoutTests
{
    [Fact]
    public void Default_HasNameSizeModified()
    {
        var layout = new ColumnLayout();
        var kinds = layout.Columns.Select(c => c.Kind).ToList();
        Assert.Equal([ColumnKind.Name, ColumnKind.Size, ColumnKind.Modified], kinds);
        Assert.All(layout.Columns, c => Assert.True(c.Visible));
    }

    [Fact]
    public void DuplicateKinds_AreSkipped()
    {
        var layout = new ColumnLayout(
        [
            new ColumnModel { Kind = ColumnKind.Name, Title = "Имя" },
            new ColumnModel { Kind = ColumnKind.Name, Title = "Дубликат" },
            new ColumnModel { Kind = ColumnKind.Size, Title = "Размер" },
            new ColumnModel { Kind = ColumnKind.Modified, Title = "Дата" },
        ]);
        Assert.Equal(3, layout.Columns.Count);
        Assert.Equal("Имя", layout.Find(ColumnKind.Name)!.Title);
    }

    [Fact]
    public void MissingRequiredColumns_AreAdded()
    {
        var layout = new ColumnLayout([new ColumnModel { Kind = ColumnKind.Extension, Title = "Расш." }]);
        // Имя, размер и дата добавляются автоматически
        Assert.NotNull(layout.Find(ColumnKind.Name));
        Assert.NotNull(layout.Find(ColumnKind.Size));
        Assert.NotNull(layout.Find(ColumnKind.Modified));
        Assert.NotNull(layout.Find(ColumnKind.Extension));
    }

    [Fact]
    public void SetVisible_HidesColumn()
    {
        var layout = new ColumnLayout();
        layout.SetVisible(ColumnKind.Size, false);
        Assert.False(layout.Find(ColumnKind.Size)!.Visible);
        Assert.DoesNotContain(ColumnKind.Size, layout.VisibleColumns.Select(c => c.Kind));
    }

    [Fact]
    public void SetVisible_Name_CannotBeHidden()
    {
        var layout = new ColumnLayout();
        layout.SetVisible(ColumnKind.Name, false);
        Assert.True(layout.Find(ColumnKind.Name)!.Visible);
    }

    [Fact]
    public void Move_ReordersColumns()
    {
        var layout = new ColumnLayout();
        layout.Move(ColumnKind.Modified, -1); // дата — на позицию размера
        Assert.Equal(
            [ColumnKind.Name, ColumnKind.Modified, ColumnKind.Size],
            layout.Columns.Select(c => c.Kind).ToArray());
        layout.Move(ColumnKind.Size, -1); // размер — на позицию даты (возврат)
        Assert.Equal(
            [ColumnKind.Name, ColumnKind.Size, ColumnKind.Modified],
            layout.Columns.Select(c => c.Kind).ToArray());
    }

    [Fact]
    public void Move_OutOfRange_DoesNothing()
    {
        var layout = new ColumnLayout();
        layout.Move(ColumnKind.Name, -1);  // уже первая
        layout.Move(ColumnKind.Modified, +1); // уже последняя
        Assert.Equal(
            [ColumnKind.Name, ColumnKind.Size, ColumnKind.Modified],
            layout.Columns.Select(c => c.Kind).ToArray());
    }

    [Fact]
    public void SetProperties_UpdatesTitleAndWidth()
    {
        var layout = new ColumnLayout();
        layout.SetProperties(ColumnKind.Size, "Bytes", 120);
        var col = layout.Find(ColumnKind.Size)!;
        Assert.Equal("Bytes", col.Title);
        Assert.Equal(120, col.Width);
    }

    [Fact]
    public void Changed_Event_FiresOnModification()
    {
        var layout = new ColumnLayout();
        var fired = 0;
        layout.Changed += () => fired++;
        layout.SetVisible(ColumnKind.Size, false);
        layout.Move(ColumnKind.Modified, -1);
        Assert.Equal(2, fired);
    }
}

/// <summary>Тесты форматирования значений столбцов (Этап 15).</summary>
public class ColumnTextResolverTests
{
    private static FileEntry Sample() => new()
    {
        FullPath = @"C:\data\report.txt",
        Name = "report.txt",
        Size = 2048,
        Modified = new DateTime(2026, 5, 1, 12, 30, 0),
        Attributes = FileAttributes.Hidden | FileAttributes.ReadOnly,
    };

    [Fact]
    public void Resolve_Name_Size_Modified_Extension()
    {
        var e = Sample();
        Assert.Equal("report.txt", ColumnTextResolver.Resolve(ColumnKind.Name, e));
        Assert.Equal("2.0 КБ", ColumnTextResolver.Resolve(ColumnKind.Size, e));
        Assert.Equal("01.05.2026 12:30", ColumnTextResolver.Resolve(ColumnKind.Modified, e));
        Assert.Equal(".txt", ColumnTextResolver.Resolve(ColumnKind.Extension, e));
    }

    [Fact]
    public void Resolve_ParentEntry_ShowsDots()
    {
        Assert.Equal("..", ColumnTextResolver.Resolve(ColumnKind.Name, FileEntry.ParentEntry));
    }

    [Fact]
    public void FormatAttributes_ListsFlags()
    {
        var attrs = ColumnTextResolver.FormatAttributes(Sample());
        Assert.Contains("скрытый", attrs);
        Assert.Contains("только чтение", attrs);
    }

    [Fact]
    public void FormatAttributes_Directory()
    {
        var dir = new FileEntry { FullPath = @"C:\data", Name = "data", IsDirectory = true };
        Assert.Equal("каталог", ColumnTextResolver.FormatAttributes(dir));
    }

    [Fact]
    public void FormatAttributes_NormalFile()
    {
        var file = new FileEntry { FullPath = @"C:\a.txt", Name = "a.txt" };
        Assert.Equal("обычный", ColumnTextResolver.FormatAttributes(file));
    }
}