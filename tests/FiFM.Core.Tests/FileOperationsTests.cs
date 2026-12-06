using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сервисных операций: создание, переименование, удаление,
/// копирование и перемещение — включая ошибки и коллизии имён.
/// </summary>
public class FileOperationsTests : TempDirFixture
{
    private readonly FileOperations _ops;

    public FileOperationsTests() => _ops = new FileOperations(Fs);

    /// <summary>Создание каталога: успех и конфликт имён.</summary>
    [Fact]
    public void CreateDirectory_SuccessAndConflict()
    {
        var ok = _ops.CreateDirectory(Root, "folder1");
        Assert.True(ok.Succeeded);
        Assert.True(Directory.Exists(Path.Combine(Root, "folder1")));

        var dup = _ops.CreateDirectory(Root, "folder1");
        Assert.False(dup.Succeeded);
        Assert.Single(dup.Errors);
    }

    /// <summary>Создание файла: успех и конфликт имён.</summary>
    [Fact]
    public void CreateFile_SuccessAndConflict()
    {
        var ok = _ops.CreateFile(Root, "file.txt");
        Assert.True(ok.Succeeded);
        Assert.True(File.Exists(Path.Combine(Root, "file.txt")));

        var dup = _ops.CreateFile(Root, "file.txt");
        Assert.False(dup.Succeeded);
    }

    /// <summary>Переименование файла: успех, конфликт, несуществующий источник.</summary>
    [Fact]
    public void Rename_SuccessAndConflict()
    {
        var file = MakeFile("old.txt", "data");
        var ok = _ops.Rename(file, "new.txt");
        Assert.True(ok.Succeeded);
        Assert.True(File.Exists(Path.Combine(Root, "new.txt")));

        // Конфликт: целевое имя занято
        MakeFile("taken.txt");
        var dup = _ops.Rename(Path.Combine(Root, "new.txt"), "taken.txt");
        Assert.False(dup.Succeeded);

        // Несуществующий источник — ошибка, а не исключение
        var missing = _ops.Rename(Path.Combine(Root, "нет.txt"), "x.txt");
        Assert.False(missing.Succeeded);
    }

    /// <summary>Переименование в то же имя — no-op, успех.</summary>
    [Fact]
    public void Rename_SameName_IsNoOp()
    {
        var file = MakeFile("same.txt");
        var result = _ops.Rename(file, "same.txt");
        Assert.True(result.Succeeded);
        Assert.Equal(0, result.ProcessedCount);
    }

    /// <summary>Удаление файлов и каталогов; частично занятый файл даёт ошибки.</summary>
    [Fact]
    public void Delete_FilesAndDirs()
    {
        var file = MakeFile("d.txt");
        var dir = MakeDir("ddir");
        File.WriteAllText(Path.Combine(dir, "inner.txt"), "1");

        var items = new List<FileEntry>
        {
            new() { FullPath = file, Name = "d.txt", IsDirectory = false, Size = 1 },
            new() { FullPath = dir, Name = "ddir", IsDirectory = true },
        };
        var result = _ops.Delete(items);
        Assert.True(result.Succeeded);
        Assert.Equal(2, result.ProcessedCount);
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(dir));
    }

    /// <summary>Удаление несуществующего каталога возвращает ошибку в списке.</summary>
    [Fact]
    public void Delete_MissingDirectory_ReportsError()
    {
        // На Windows File.Delete не бросает исключение для отсутствующего файла,
        // поэтому проверяем поведение на каталоге
        var items = new List<FileEntry>
        {
            new() { FullPath = Path.Combine(Root, "нет"), Name = "нет", IsDirectory = true },
        };
        var result = _ops.Delete(items);
        Assert.False(result.Succeeded);
        Assert.Single(result.Errors);
    }

    /// <summary>Копирование файла в другой каталог.</summary>
    [Fact]
    public void Copy_File_ToDir()
    {
        var src = MakeFile("src.txt", "content");
        var dst = MakeDir("dst");
        var items = new List<FileEntry> { new() { FullPath = src, Name = "src.txt", Size = 7 } };

        var result = _ops.Copy(items, dst, overwrite: false);
        Assert.True(result.Succeeded);
        Assert.Equal("content", File.ReadAllText(Path.Combine(dst, "src.txt")));
        Assert.True(File.Exists(src)); // источник остаётся
    }

    /// <summary>Копирование каталога рекурсивно.</summary>
    [Fact]
    public void Copy_Directory_Recursive()
    {
        var src = MakeDir("csrc");
        Directory.CreateDirectory(Path.Combine(src, "sub"));
        File.WriteAllText(Path.Combine(src, "sub", "f.txt"), "1");
        var dst = MakeDir("cdst");

        var items = new List<FileEntry> { new() { FullPath = src, Name = "csrc", IsDirectory = true } };
        var result = _ops.Copy(items, dst, overwrite: false);
        Assert.True(result.Succeeded);
        Assert.Equal("1", File.ReadAllText(Path.Combine(dst, "csrc", "sub", "f.txt")));
    }

    /// <summary>Прогресс копирования вызывается и заканчивается полным.</summary>
    [Fact]
    public void Copy_ReportsProgress()
    {
        var src = MakeFile("p.txt");
        var dst = MakeDir("pdst");
        var reports = new List<FileOperationProgress>();
        var items = new List<FileEntry> { new() { FullPath = src, Name = "p.txt" } };

        _ops.Copy(items, dst, false, reports.Add);

        Assert.NotEmpty(reports);
        Assert.Equal(1, reports[^1].Total);
        Assert.Equal(1, reports[^1].Processed);
        Assert.Equal(1.0, reports[^1].Fraction, 3);
    }

    /// <summary>Некорректный целевой каталог — ошибка, а не исключение.</summary>
    [Fact]
    public void Copy_InvalidDest_ReportsError()
    {
        var src = MakeFile("x.txt");
        var items = new List<FileEntry> { new() { FullPath = src, Name = "x.txt" } };
        var result = _ops.Copy(items, Path.Combine(Root, "нет"), false);
        Assert.False(result.Succeeded);
    }

    /// <summary>Перемещение файла в другой каталог (источник исчезает).</summary>
    [Fact]
    public void Move_File_RemovesSource()
    {
        var src = MakeFile("m.txt", "1");
        var dst = MakeDir("mdst");
        var items = new List<FileEntry> { new() { FullPath = src, Name = "m.txt" } };

        var result = _ops.Move(items, dst, false);
        Assert.True(result.Succeeded);
        Assert.False(File.Exists(src));
        Assert.True(File.Exists(Path.Combine(dst, "m.txt")));
    }

    /// <summary>Перемещение каталога внутрь самого себя запрещено.</summary>
    [Fact]
    public void Move_IntoSelf_ReportsError()
    {
        var dir = MakeDir("self");
        var items = new List<FileEntry> { new() { FullPath = dir, Name = "self", IsDirectory = true } };
        var result = _ops.Move(items, dir, false);
        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Contains("самого себя"));
    }

    /// <summary>Перемещение каталога в другой каталог.</summary>
    [Fact]
    public void Move_Directory_Works()
    {
        var src = MakeDir("mdir");
        File.WriteAllText(Path.Combine(src, "f.txt"), "1");
        var dst = MakeDir("mdest");

        var items = new List<FileEntry> { new() { FullPath = src, Name = "mdir", IsDirectory = true } };
        var result = _ops.Move(items, dst, false);
        Assert.True(result.Succeeded);
        Assert.False(Directory.Exists(src));
        Assert.True(File.Exists(Path.Combine(dst, "mdir", "f.txt")));
    }
}
