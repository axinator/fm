using System.Text;
using FiFM.Core.Archives;
using SharpCompress.Compressors.BZip2;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты ARC-03: форматы BZip2 (.bz2) и XZ (.xz) — однофайловое сжатие
/// через SharpCompress; приоритет поставщиков для составных расширений
/// .tar.bz2/.tar.xz. Образец .bz2 создаётся встроенным кодировщиком
/// BZip2Stream (режим Compress).
/// </summary>
public class Bz2XzArchiveTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_bzxz_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>Создаёт .bz2-файл встроенным BZip2Stream (режим Compress).</summary>
    private string CreateBz2(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bz2 = BZip2Stream.Create(output, SharpCompress.Compressors.CompressionMode.Compress, decompressConcatenated: false);
        bz2.Write(Encoding.UTF8.GetBytes(content));
        return path;
    }

    // ===== BZip2 (.bz2) =====

    [Fact]
    public void Bz2_CanOpen_OnlyBz2Extension()
    {
        var provider = new BZip2ArchiveProvider();
        Assert.True(provider.CanOpen("data.bz2"));
        Assert.True(provider.CanOpen("DATA.BZ2"));
        Assert.False(provider.CanOpen("data.gz"));
        Assert.False(provider.CanOpen("data.tar.bz2")); // составное — отдельный поставщик
    }

    [Fact]
    public void Bz2_RoundTrip_ListAndExtract()
    {
        var content = "данные для bz2 — проверка ARC-03";
        var file = CreateBz2("sample.bz2", content);
        var provider = new BZip2ArchiveProvider();

        // Список: одна запись без окончания .bz2
        var entries = provider.List(file);
        var entry = Assert.Single(entries);
        Assert.Equal("sample", entry.Name);
        Assert.False(entry.IsDirectory);

        // Извлечение: содержимое восстановлено
        var target = Path.Combine(_dir, "out");
        Assert.Equal(1, provider.Extract(file, "sample", target, overwrite: true));
        Assert.Equal(content, File.ReadAllText(Path.Combine(target, "sample")));

        // Чтение через поток
        using var stream = provider.OpenEntry(file, "sample");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        Assert.Equal(content, reader.ReadToEnd());
    }

    [Fact]
    public void Bz2_Extract_OverwriteFalse_SkipsExisting()
    {
        var file = CreateBz2("sample2.bz2", "x");
        var target = Path.Combine(_dir, "out2");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "sample2"), "старое");
        var provider = new BZip2ArchiveProvider();
        Assert.Equal(0, provider.Extract(file, "sample2", target, overwrite: false));
        Assert.Equal("старое", File.ReadAllText(Path.Combine(target, "sample2")));
    }

    // ===== XZ (.xz) =====

    [Fact]
    public void Xz_CanOpen_OnlyXzExtension()
    {
        var provider = new XzArchiveProvider();
        Assert.True(provider.CanOpen("data.xz"));
        Assert.True(provider.CanOpen("DATA.XZ"));
        Assert.False(provider.CanOpen("data.bz2"));
        Assert.False(provider.CanOpen("data.tar.xz")); // составное — отдельный поставщик
    }

    [Fact]
    public void Xz_List_ReturnsSingleEntry()
    {
        // XZ-поставщик читает только распаковку; для списка достаточно метаданных файла
        var file = Path.Combine(_dir, "sample.xz");
        File.WriteAllBytes(file, new byte[] { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 }); // «magic» XZ
        var provider = new XzArchiveProvider();
        var entry = Assert.Single(provider.List(file));
        Assert.Equal("sample", entry.Name);
    }

    // ===== Приоритет поставщиков и интеграция с сервисом =====

    [Fact]
    public void Service_TarBz2_ResolvesToTarBz2Provider()
    {
        // Составное расширение .tar.bz2 должно распознаваться как tar-архив,
        // а не как однофайловый bz2-поток
        var service = new ArchiveService();
        Assert.True(service.IsSupportedArchive("archive.tar.bz2"));
        Assert.Equal("tar.bz2", service.GetFormat("archive.tar.bz2"));
        Assert.Equal("bz2", service.GetFormat("archive.bz2"));
        Assert.Equal("xz", service.GetFormat("archive.xz"));
        Assert.Equal("tar.xz", service.GetFormat("archive.tar.xz"));
    }

    [Fact]
    public void Service_SupportsBz2AndXz()
    {
        var service = new ArchiveService();
        Assert.True(service.IsSupportedArchive("file.bz2"));
        Assert.True(service.IsSupportedArchive("file.xz"));
    }
}