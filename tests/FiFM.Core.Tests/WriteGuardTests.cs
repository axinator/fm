using System.IO;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты ограничений записи (EDIT-03): проверка права записи перед
/// сохранением — отсутствующий файл, каталог, атрибут «только чтение».
/// </summary>
public class WriteGuardTests
{
    /// <summary>Файл не найден — запись запрещена с понятной причиной.</summary>
    [Fact]
    public void CheckWritable_MissingFile_ReportsNotFound()
    {
        var reason = WriteGuard.CheckWritable(null);
        Assert.NotNull(reason);
        Assert.Contains("не найден", reason);
    }

    /// <summary>Каталог — запись невозможна.</summary>
    [Fact]
    public void CheckWritable_Directory_ReportsDirectory()
    {
        var dir = new FileEntry { FullPath = "/work", Name = "work", IsDirectory = true };
        var reason = WriteGuard.CheckWritable(dir);
        Assert.NotNull(reason);
        Assert.Contains("каталог", reason);
    }

    /// <summary>Атрибут «только чтение» — запись запрещена.</summary>
    [Fact]
    public void CheckWritable_ReadOnlyFile_ReportsReadOnly()
    {
        var file = new FileEntry
        {
            FullPath = "/work/a.txt",
            Name = "a.txt",
            Attributes = FileAttributes.ReadOnly,
        };
        var reason = WriteGuard.CheckWritable(file);
        Assert.NotNull(reason);
        Assert.Contains("только чтение", reason);
    }

    /// <summary>Обычный файл — запись разрешена (null).</summary>
    [Fact]
    public void CheckWritable_NormalFile_AllowsWrite()
    {
        var file = new FileEntry { FullPath = "/work/a.txt", Name = "a.txt" };
        Assert.Null(WriteGuard.CheckWritable(file));
    }

    /// <summary>EnsureWritable бросает исключение с причиной и не мешает записи.</summary>
    [Fact]
    public void EnsureWritable_ThrowsOnReadOnly_AndPassesNormal()
    {
        var readOnly = new FileEntry
        {
            FullPath = "/work/a.txt",
            Name = "a.txt",
            Attributes = FileAttributes.ReadOnly,
        };
        var ex = Assert.Throws<InvalidDataException>(() => WriteGuard.EnsureWritable(readOnly));
        Assert.Contains("только чтение", ex.Message);

        var normal = new FileEntry { FullPath = "/work/b.txt", Name = "b.txt" };
        WriteGuard.EnsureWritable(normal); // без исключений
    }
}