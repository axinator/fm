using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты комментария архива и SFX (<see cref="ArchiveExtrasService"/>, ARC-09).</summary>
public sealed class ArchiveExtrasServiceTests : IDisposable
{
    private readonly string _dir;

    public ArchiveExtrasServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "fifm-arc09-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    private string MakeZip(string name, params (string Entry, string Content)[] entries)
    {
        var path = Path.Combine(_dir, name);
        using var fs = File.Create(path);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = zip.CreateEntry(entryName);
            using var s = entry.Open();
            s.Write(Encoding.UTF8.GetBytes(content));
        }
        return path;
    }

    [Fact]
    public void SetGetComment_RoundTrip()
    {
        var zip = MakeZip("c.zip", ("a.txt", "данные"));
        ArchiveExtrasService.SetComment(zip, "Мой комментарий");
        Assert.Equal("Мой комментарий", ArchiveExtrasService.GetComment(zip));
    }

    [Fact]
    public void GetComment_NoComment_Empty()
    {
        var zip = MakeZip("n.zip", ("a.txt", "x"));
        Assert.Equal(string.Empty, ArchiveExtrasService.GetComment(zip));
    }

    [Fact]
    public void SetComment_ReplacesExisting()
    {
        var zip = MakeZip("r.zip", ("a.txt", "x"));
        ArchiveExtrasService.SetComment(zip, "первый");
        ArchiveExtrasService.SetComment(zip, "второй");
        Assert.Equal("второй", ArchiveExtrasService.GetComment(zip));
    }

    [Fact]
    public void SetComment_MissingArchive_Throws()
    {
        Assert.Throws<FileNotFoundException>(
            () => ArchiveExtrasService.SetComment(Path.Combine(_dir, "no.zip"), "x"));
        Assert.Throws<FileNotFoundException>(
            () => ArchiveExtrasService.GetComment(Path.Combine(_dir, "no.zip")));
    }

    [Fact]
    public void CreateSfx_ThenExtractSfx_RoundTrip()
    {
        var zip = MakeZip("s.zip", ("файл.txt", "содержимое"), ("dir/вложен.txt", "внутри"));
        var sfx = Path.Combine(_dir, "setup.bat");
        var result = ArchiveExtrasService.CreateSfx(zip, sfx);
        Assert.Equal(sfx, result);
        Assert.True(new FileInfo(sfx).Length > new FileInfo(zip).Length); // bat-заголовок + zip

        var dest = Path.Combine(_dir, "out");
        int count = ArchiveExtrasService.ExtractSfx(sfx, dest);
        Assert.Equal(2, count);
        Assert.Equal("содержимое", File.ReadAllText(Path.Combine(dest, "файл.txt")));
        Assert.Equal("внутри", File.ReadAllText(Path.Combine(dest, "dir", "вложен.txt")));
    }

    [Fact]
    public void CreateSfx_Existing_Throws_UnlessOverwrite()
    {
        var zip = MakeZip("e.zip", ("a.txt", "x"));
        var sfx = Path.Combine(_dir, "e.bat");
        ArchiveExtrasService.CreateSfx(zip, sfx);
        Assert.Throws<IOException>(() => ArchiveExtrasService.CreateSfx(zip, sfx));
        ArchiveExtrasService.CreateSfx(zip, sfx, overwrite: true); // без исключения
    }

    [Fact]
    public void CreateSfx_MissingArchive_Throws()
    {
        Assert.Throws<FileNotFoundException>(
            () => ArchiveExtrasService.CreateSfx(Path.Combine(_dir, "no.zip"), Path.Combine(_dir, "x.bat")));
    }

    [Fact]
    public void ExtractSfx_NoMarker_Throws()
    {
        var fake = Path.Combine(_dir, "fake.bat");
        File.WriteAllText(fake, "echo не sfx");
        Assert.Throws<InvalidDataException>(
            () => ArchiveExtrasService.ExtractSfx(fake, Path.Combine(_dir, "out")));
    }

    [Fact]
    public void ExtractSfx_MissingFile_Throws()
    {
        Assert.Throws<FileNotFoundException>(
            () => ArchiveExtrasService.ExtractSfx(Path.Combine(_dir, "no.bat"), _dir));
    }

    [Fact]
    public void CreateSfx_WithRunAfter_ContainsRunCommand()
    {
        var zip = MakeZip("run.zip", ("app.exe", "MZ"));
        var sfx = Path.Combine(_dir, "run.bat");
        ArchiveExtrasService.CreateSfx(zip, sfx, runAfterExtract: "app.exe");
        var all = Encoding.Default.GetString(File.ReadAllBytes(sfx));
        Assert.Contains("app.exe", all);
        Assert.Contains(ArchiveExtrasService.SfxMarker, all);
    }
}