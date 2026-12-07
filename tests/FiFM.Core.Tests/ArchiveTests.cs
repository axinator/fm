using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты подсистемы архивов: путь-схема, ZIP, gzip, TAR,
/// извлечение, повреждённые архивы и маршрутизация ArchiveService.
/// </summary>
public class ArchiveTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_arch_" + Guid.NewGuid().ToString("N")[..8]);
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

    private static string CreateZip(string path, params (string Name, string Content)[] entries)
    {
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var (name, content) in entries)
        {
            var entry = zip.CreateEntry(name);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }
        return path;
    }

    // ===== ArchivePath =====

    [Theory]
    [InlineData("zip:C:\\a.zip", true)]
    [InlineData("gz:/tmp/f.txt.gz", true)]
    [InlineData("C:\\a.zip", false)]
    [InlineData("", false)]
    public void IsArchive_DetectsSchemes(string path, bool expected) =>
        Assert.Equal(expected, ArchivePath.IsArchive(path));

    [Fact]
    public void Zip_GetArchiveFile_ExtractsPath()
    {
        Assert.Equal("C:\\a.zip", ArchivePath.GetArchiveFile("zip:C:\\a.zip"));
        Assert.Null(ArchivePath.GetArchiveFile("C:\\a.zip"));
    }

    // ===== ZIP-поставщик =====

    [Fact]
    public void Zip_List_ReturnsEntries()
    {
        var zipPath = CreateZip(Path.Combine(_dir, "a.zip"),
            ("dir/file.txt", "текст"),
            ("root.txt", "корень"));
        var provider = new ZipArchiveProvider();
        var entries = provider.List(zipPath);
        Assert.Contains(entries, e => e.Name == "dir/file.txt" && !e.IsDirectory);
        Assert.Contains(entries, e => e.Name == "root.txt");
    }

    [Fact]
    public void Zip_OpenEntry_ReadsContent()
    {
        var zipPath = CreateZip(Path.Combine(_dir, "a.zip"), ("f.txt", "содержимое"));
        var provider = new ZipArchiveProvider();
        using var stream = provider.OpenEntry(zipPath, "f.txt");
        using var reader = new StreamReader(stream);
        Assert.Equal("содержимое", reader.ReadToEnd());
    }

    [Fact]
    public void Zip_Extract_CreatesFiles()
    {
        var zipPath = CreateZip(Path.Combine(_dir, "a.zip"), ("sub/f.txt", "данные"));
        var target = Path.Combine(_dir, "out");
        var count = new ZipArchiveProvider().Extract(zipPath, "sub/f.txt", target, overwrite: false);
        Assert.Equal(1, count);
        Assert.Equal("данные", File.ReadAllText(Path.Combine(target, "sub", "f.txt")));
    }

    [Fact]
    public void Zip_Extract_OverwriteRespected()
    {
        var zipPath = CreateZip(Path.Combine(_dir, "a.zip"), ("f.txt", "новое"));
        var target = Path.Combine(_dir, "out");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "f.txt"), "старое");
        Assert.Equal(0, new ZipArchiveProvider().Extract(zipPath, "f.txt", target, overwrite: false));
        Assert.Equal("старое", File.ReadAllText(Path.Combine(target, "f.txt")));
        Assert.Equal(1, new ZipArchiveProvider().Extract(zipPath, "f.txt", target, overwrite: true));
        Assert.Equal("новое", File.ReadAllText(Path.Combine(target, "f.txt")));
    }

    [Fact]
    public void Zip_Corrupted_Throws()
    {
        var bad = Path.Combine(_dir, "bad.zip");
        File.WriteAllText(bad, "не архив");
        Assert.ThrowsAny<Exception>(() => new ZipArchiveProvider().List(bad));
    }

    // ===== gzip-поставщик =====

    [Fact]
    public void Gzip_List_And_Extract()
    {
        var source = WriteFile("f.txt");
        var gzPath = Path.Combine(_dir, "f.txt.gz");
        using (var input = File.OpenRead(source))
        using (var output = File.Create(gzPath))
            { var gz = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionMode.Compress); input.CopyTo(gz); gz.Dispose(); }

        var provider = new GzipArchiveProvider();
        var entries = provider.List(gzPath);
        Assert.Single(entries);
        Assert.Equal("f.txt", entries[0].Name);

        var target = Path.Combine(_dir, "out");
        Assert.Equal(1, provider.Extract(gzPath, "f.txt", target, overwrite: false));
        Assert.True(File.Exists(Path.Combine(target, "f.txt")));
    }

    // ===== TAR-поставщик =====

    /// <summary>Создаёт минимальный TAR-архив (ustar, без расширений).</summary>
    private static void CreateTar(string path, params (string Name, string Content)[] entries)
    {
        using var output = File.Create(path);
        foreach (var (name, content) in entries)
        {
            var data = Encoding.UTF8.GetBytes(content);
            var header = new byte[512];
            WriteAscii(header, 0, name);
            WriteOctal(header, 100, 0b110_100_100); // права 0644
            WriteOctal(header, 108, 0);             // uid
            WriteOctal(header, 116, 0);             // gid
            WriteOctal(header, 124, data.Length);   // размер
            WriteOctal(header, 136, 1700000000);    // mtime
            header[156] = (byte)'0';                // тип — обычный файл
            WriteAscii(header, 257, "ustar");       // магическая сигнатура
            output.Write(header);
            output.Write(data);
            var pad = (512 - data.Length % 512) % 512;
            output.Write(new byte[pad]);
        }
        output.Write(new byte[1024]); // два нулевых блока — конец архива
    }

    private static void WriteAscii(byte[] buffer, int offset, string text) =>
        Encoding.ASCII.GetBytes(text).CopyTo(buffer, offset);

    private static void WriteOctal(byte[] buffer, int offset, long value)
    {
        var text = Convert.ToString(value, 8).PadLeft(11, '0');
        WriteAscii(buffer, offset, text);
        buffer[offset + 11] = 0;
    }

    [Fact]
    public void Tar_List_ReturnsEntries()
    {
        var tarPath = Path.Combine(_dir, "a.tar");
        CreateTar(tarPath, ("one.txt", "первый"), ("two.txt", "второй"));
        var entries = new TarArchiveProvider().List(tarPath);
        Assert.Equal(2, entries.Count);
        Assert.Equal("one.txt", entries[0].Name);
        Assert.Equal("второй", entries[1].Name is "two.txt" ? "второй" : "");
    }

    [Fact]
    public void Tar_OpenEntry_And_Extract()
    {
        var tarPath = Path.Combine(_dir, "a.tar");
        CreateTar(tarPath, ("sub/file.txt", "содержимое"));
        var provider = new TarArchiveProvider();

        using var stream = provider.OpenEntry(tarPath, "sub/file.txt");
        using var reader = new StreamReader(stream);
        Assert.Equal("содержимое", reader.ReadToEnd());

        var target = Path.Combine(_dir, "out");
        Assert.Equal(1, provider.Extract(tarPath, "sub/file.txt", target, overwrite: false));
        Assert.Equal("содержимое", File.ReadAllText(Path.Combine(target, "sub", "file.txt")));
    }

    [Fact]
    public void Tar_Gzipped_Extracts()
    {
        var tarPath = Path.Combine(_dir, "a.tar");
        CreateTar(tarPath, ("f.txt", "gzipped"));
        var gzPath = Path.Combine(_dir, "a.tar.gz");
        using (var input = File.OpenRead(tarPath))
        using (var output = File.Create(gzPath))
            { var gz = new System.IO.Compression.GZipStream(output, System.IO.Compression.CompressionMode.Compress); input.CopyTo(gz); gz.Dispose(); }

        var provider = new TarArchiveProvider();
        Assert.True(provider.CanOpen(gzPath));
        using var stream = provider.OpenEntry(gzPath, "f.txt");
        using var reader = new StreamReader(stream);
        Assert.Equal("gzipped", reader.ReadToEnd());
    }

    // ===== ArchiveService =====

    [Fact]
    public void Service_RoutesByFormat()
    {
        var service = new ArchiveService();
        var zip = CreateZip(Path.Combine(_dir, "a.zip"), ("f.txt", "z"));
        Assert.Equal("zip", service.GetFormat(zip));
        Assert.True(service.IsSupportedArchive(zip));
        Assert.Equal("z", service.ReadEntryText(zip, "f.txt"));
    }

    [Fact]
    public void Service_ExtractAll()
    {
        var service = new ArchiveService();
        var zip = CreateZip(Path.Combine(_dir, "a.zip"), ("a.txt", "1"), ("b.txt", "2"));
        var target = Path.Combine(_dir, "out");
        Assert.Equal(2, service.ExtractAll(zip, target, overwrite: false));
        Assert.True(File.Exists(Path.Combine(target, "a.txt")));
        Assert.True(File.Exists(Path.Combine(target, "b.txt")));
    }

    [Fact]
    public void Service_Unsupported_Throws()
    {
        var service = new ArchiveService();
        var file = WriteFile("x.r00");
        Assert.False(service.IsSupportedArchive(file));
        Assert.Throws<NotSupportedException>(() => service.List(file));
    }

    [Fact]
    public void Service_MissingEntry_Throws()
    {
        var service = new ArchiveService();
        var zip = CreateZip(Path.Combine(_dir, "a.zip"), ("f.txt", "x"));
        Assert.Throws<FileNotFoundException>(() => service.ReadEntryText(zip, "нет.txt"));
    }
}