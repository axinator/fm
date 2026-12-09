using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты ARC-03: дополнительные форматы — Zstandard (.zst, BCL),
/// 7z и RAR (SharpCompress, чтение), универсальная схема пути ArchivePath.
/// Тест 7z использует внешний 7-Zip для создания образца и пропускается,
/// если он не установлен.
/// </summary>
public class ArchiveFormatTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_fmt_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>Создаёт .zst-файл встроенным ZstandardStream (BCL).</summary>
    private string CreateZst(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var zstd = new ZstandardStream(output, CompressionLevel.Optimal);
        zstd.Write(Encoding.UTF8.GetBytes(content));
        return path;
    }

    // ===== ArchivePath: универсальная схема =====

    [Fact]
    public void ArcScheme_IsArchiveAndRoundTrip()
    {
        var path = ArchivePath.Arc(_dir + "\\file.7z");
        Assert.True(ArchivePath.IsArchive(path));
        Assert.Equal(_dir + "\\file.7z", ArchivePath.GetArchiveFile(path));
    }

    [Fact]
    public void NonArchive_IsNotArchive()
    {
        Assert.False(ArchivePath.IsArchive(_dir + "\\file.txt"));
        Assert.Null(ArchivePath.GetArchiveFile(_dir + "\\file.txt"));
    }

    // ===== Zstandard (.zst) =====

    [Fact]
    public void Zstd_CanOpen_OnlyZstExtension()
    {
        var provider = new ZstandardArchiveProvider();
        Assert.True(provider.CanOpen("data.zst"));
        Assert.False(provider.CanOpen("data.gz"));
        Assert.Equal("zst", provider.Format);
    }

    [Fact]
    public void Zstd_List_SingleEntryWithoutExtension()
    {
        var path = CreateZst("note.txt.zst", "zstd-контент");
        var entries = new ZstandardArchiveProvider().List(path);
        var entry = Assert.Single(entries);
        Assert.Equal("note.txt", entry.Name);
        Assert.False(entry.IsDirectory);
    }

    [Fact]
    public void Zstd_OpenEntry_RoundTrips()
    {
        var path = CreateZst("note.txt.zst", "проверка");
        using var stream = new ZstandardArchiveProvider().OpenEntry(path, "note.txt");
        using var reader = new StreamReader(stream);
        Assert.Equal("проверка", reader.ReadToEnd());
    }

    [Fact]
    public void Zstd_Extract_WritesFile()
    {
        var path = CreateZst("note.txt.zst", "извлечено");
        var target = Path.Combine(_dir, "out");
        var count = new ZstandardArchiveProvider().Extract(path, "note.txt", target, overwrite: false);
        Assert.Equal(1, count);
        Assert.Equal("извлечено", File.ReadAllText(Path.Combine(target, "note.txt"), Encoding.UTF8));
    }

    [Fact]
    public void Zstd_ServiceRoutesByExtension()
    {
        var path = CreateZst("a.zst", "данные");
        var service = new ArchiveService();
        Assert.True(service.IsSupportedArchive(path));
        Assert.Equal("zst", service.GetFormat(path));
    }

    // ===== 7z / RAR (SharpCompress) =====

    [Theory]
    [InlineData("game.7z", true, "7z")]
    [InlineData("archive.RAR", true, "rar")]
    [InlineData("file.zip", false, "7z")]
    [InlineData("file.7z", false, "rar")]
    public void SharpCompress_CanOpen_ByExtension(string file, bool expected, string format)
    {
        var provider = format == "7z"
            ? new SharpCompressArchiveProvider("7z", ".7z")
            : new SharpCompressArchiveProvider("rar", ".rar");
        Assert.Equal(expected, provider.CanOpen(file));
    }

    [Fact]
    public void SharpCompress_ServiceRoutes7zAndRar()
    {
        var service = new ArchiveService();
        Assert.Equal("7z", service.GetFormat("x.7z"));
        Assert.Equal("rar", service.GetFormat("x.rar"));
        Assert.True(service.IsSupportedArchive("x.7z"));
        Assert.True(service.IsSupportedArchive("x.rar"));
    }

    /// <summary>Путь к внешнему 7-Zip; null, если не установлен.</summary>
    private static string? Find7Zip()
    {
        foreach (var candidate in new[]
        {
            @"C:\Program Files\7-Zip\7z.exe",
            @"C:\Program Files (x86)\7-Zip\7z.exe",
        })
            if (File.Exists(candidate)) return candidate;

        return null;
    }

    [Fact]
    public void SevenZip_ListAndExtract_WithRealArchive()
    {
        var sevenZip = Find7Zip();
        if (sevenZip is null) return; // 7-Zip не установлен — тест пропускается

        // образец: каталог с файлами
        var srcDir = Path.Combine(_dir, "src");
        Directory.CreateDirectory(srcDir);
        File.WriteAllText(Path.Combine(srcDir, "a.txt"), "первый", Encoding.UTF8);
        Directory.CreateDirectory(Path.Combine(srcDir, "sub"));
        File.WriteAllText(Path.Combine(srcDir, "sub", "b.txt"), "второй", Encoding.UTF8);

        var archive = Path.Combine(_dir, "sample.7z");
        using (var proc = Process.Start(new ProcessStartInfo
        {
            FileName = sevenZip,
            Arguments = $"a -y \"{archive}\" \"{srcDir}\\*\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        })!)
        {
            proc!.WaitForExit();
            Assert.Equal(0, proc.ExitCode);
        }
        Assert.True(File.Exists(archive));

        var provider = new SharpCompressArchiveProvider("7z", ".7z");

        // список
        var entries = provider.List(archive);
        Assert.Contains(entries, e => e.Name.EndsWith("a.txt", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(entries, e => e.Name.Replace('\\', '/').EndsWith("sub/b.txt", StringComparison.OrdinalIgnoreCase));

        // извлечение
        var target = Path.Combine(_dir, "out7z");
        Directory.CreateDirectory(target);
        var count = provider.Extract(archive, "a.txt", target, overwrite: true);
        Assert.Equal(1, count);
        var extracted = Directory.GetFiles(target, "a.txt", SearchOption.AllDirectories);
        Assert.Single(extracted);
        Assert.Equal("первый", File.ReadAllText(extracted[0], Encoding.UTF8));
    }

    [Fact]
    public void SevenZip_CorruptFile_ThrowsInvalidData()
    {
        var bogus = Path.Combine(_dir, "bogus.7z");
        File.WriteAllText(bogus, "не архив");
        var provider = new SharpCompressArchiveProvider("7z", ".7z");
        Assert.Throws<InvalidDataException>(() => provider.List(bogus));
    }
}