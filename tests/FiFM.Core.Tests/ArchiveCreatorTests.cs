using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты ARC-01/ARC-02: создание ZIP-архивов (файлы и каталоги рекурсивно,
/// прогресс, перезапись) и модификация — добавление/замена/удаление записей.
/// </summary>
public class ArchiveCreatorTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_create_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string WriteFile(string name, string content = "данные")
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Encoding.UTF8);
        return path;
    }

    private static IReadOnlyList<string> NamesOf(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        return zip.Entries.Select(e => e.FullName).ToList();
    }

    private static string ReadEntry(string archive, string entryName)
    {
        using var zip = ZipFile.OpenRead(archive);
        using var reader = new StreamReader(zip.GetEntry(entryName)!.Open());
        return reader.ReadToEnd();
    }

    // ===== ARC-01: создание =====

    [Fact]
    public void CreateZip_SingleFile_CreatesArchive()
    {
        var src = WriteFile("a.txt", "привет");
        var archive = Path.Combine(_dir, "out.zip");

        var count = ArchiveCreator.CreateZip(archive, [src]);

        Assert.Equal(1, count);
        Assert.True(File.Exists(archive));
        Assert.Equal(["a.txt"], NamesOf(archive));
        Assert.Equal("привет", ReadEntry(archive, "a.txt"));
    }

    [Fact]
    public void CreateZip_Directory_RecursiveWithRootName()
    {
        WriteFile("proj/main.cs", "class A {}");
        WriteFile("proj/sub/util.cs", "class B {}");
        var archive = Path.Combine(_dir, "proj.zip");

        var count = ArchiveCreator.CreateZip(archive, [Path.Combine(_dir, "proj")]);

        Assert.Equal(2, count);
        var names = NamesOf(archive);
        Assert.Contains("proj/main.cs", names);
        Assert.Contains("proj/sub/util.cs", names);
    }

    [Fact]
    public void CreateZip_ExistingFile_WithoutOverwrite_Throws()
    {
        var src = WriteFile("a.txt");
        var archive = Path.Combine(_dir, "exists.zip");
        File.WriteAllText(archive, "старое");

        Assert.Throws<IOException>(() => ArchiveCreator.CreateZip(archive, [src]));
    }

    [Fact]
    public void CreateZip_WithOverwrite_Replaces()
    {
        var src = WriteFile("a.txt", "новое");
        var archive = Path.Combine(_dir, "exists2.zip");
        File.WriteAllText(archive, "старое");

        ArchiveCreator.CreateZip(archive, [src], overwrite: true);
        Assert.Equal("новое", ReadEntry(archive, "a.txt"));
    }

    [Fact]
    public void CreateZip_MissingPath_Throws()
    {
        var archive = Path.Combine(_dir, "miss.zip");
        Assert.Throws<FileNotFoundException>(
            () => ArchiveCreator.CreateZip(archive, [Path.Combine(_dir, "нет-такого")]));
    }

    [Fact]
    public void CreateZip_Progress_ReportsCompletion()
    {
        var a = WriteFile("a.txt");
        var b = WriteFile("b.txt");
        var archive = Path.Combine(_dir, "prog.zip");
        var reports = new List<double>();

        ArchiveCreator.CreateZip(archive, [a, b], progress: reports.Add);

        Assert.Equal([1.0 / 2, 1.0], reports);
    }

    // ===== ARC-02: модификация =====

    [Fact]
    public void AddToZip_AppendsEntries()
    {
        var a = WriteFile("a.txt");
        var archive = Path.Combine(_dir, "mod.zip");
        ArchiveCreator.CreateZip(archive, [a]);

        var b = WriteFile("b.txt", "второй");
        var count = ArchiveCreator.AddToZip(archive, [b]);

        Assert.Equal(1, count);
        Assert.Equal(["a.txt", "b.txt"], NamesOf(archive));
    }

    [Fact]
    public void AddToZip_ExistingName_Replaces()
    {
        var a = WriteFile("a.txt", "старое");
        var archive = Path.Combine(_dir, "rep.zip");
        ArchiveCreator.CreateZip(archive, [a]);

        WriteFile("a.txt", "новое"); // то же имя — перезаписываем источник
        ArchiveCreator.AddToZip(archive, [Path.Combine(_dir, "a.txt")]);

        Assert.Equal("новое", ReadEntry(archive, "a.txt"));
        Assert.Single(NamesOf(archive));
    }

    [Fact]
    public void AddToZip_NoReplace_SkipsExisting()
    {
        var a = WriteFile("a.txt", "старое");
        var archive = Path.Combine(_dir, "skip.zip");
        ArchiveCreator.CreateZip(archive, [a]);

        WriteFile("a.txt", "новое");
        var count = ArchiveCreator.AddToZip(archive, [Path.Combine(_dir, "a.txt")], replace: false);

        Assert.Equal(0, count);
        Assert.Equal("старое", ReadEntry(archive, "a.txt"));
    }

    [Fact]
    public void AddToZip_MissingArchive_Throws()
    {
        Assert.Throws<FileNotFoundException>(() =>
            ArchiveCreator.AddToZip(Path.Combine(_dir, "нет.zip"), []));
    }

    [Fact]
    public void RemoveFromZip_ByExactName_RemovesEntry()
    {
        var a = WriteFile("a.txt");
        var b = WriteFile("b.txt");
        var archive = Path.Combine(_dir, "del.zip");
        ArchiveCreator.CreateZip(archive, [a, b]);

        var removed = ArchiveCreator.RemoveFromZip(archive, ["a.txt"]);

        Assert.Equal(1, removed);
        Assert.Equal(["b.txt"], NamesOf(archive));
    }

    [Fact]
    public void RemoveFromZip_Directory_RemovesContents()
    {
        WriteFile("proj/main.cs");
        WriteFile("proj/sub/util.cs");
        WriteFile("keep.txt");
        var archive = Path.Combine(_dir, "deldir.zip");
        ArchiveCreator.CreateZip(archive, [Path.Combine(_dir, "proj"), Path.Combine(_dir, "keep.txt")]);

        var removed = ArchiveCreator.RemoveFromZip(archive, ["proj"]);

        Assert.Equal(2, removed); // каталог хранится только косвенно — удаляются оба файла
        Assert.Equal(["keep.txt"], NamesOf(archive));
    }

    [Fact]
    public void RemoveFromZip_UnknownName_Noop()
    {
        var a = WriteFile("a.txt");
        var archive = Path.Combine(_dir, "noop.zip");
        ArchiveCreator.CreateZip(archive, [a]);

        Assert.Equal(0, ArchiveCreator.RemoveFromZip(archive, ["нет-такого.txt"]));
        Assert.Equal(["a.txt"], NamesOf(archive));
    }
}