using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты ARC-07: защита от zip-slip (небезопасные имена записей, выход за
/// целевой каталог) и от zip-bomb (лимиты размера и коэффициента сжатия),
/// включая интеграцию с ZipArchiveProvider.
/// </summary>
public class ArchiveSafetyTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_safe_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    // ===== IsSafeEntryName =====

    [Theory]
    [InlineData("file.txt", true)]
    [InlineData("sub/dir/file.txt", true)]
    [InlineData("sub/dir/", true)]          // каталог
    [InlineData("a..b.txt", true)]          // «..» внутри имени — не компонент пути
    [InlineData("..", false)]
    [InlineData("../evil.txt", false)]
    [InlineData("sub/../../evil.txt", false)]
    [InlineData("/etc/passwd", false)]
    [InlineData("C:\\evil.txt", false)]
    [InlineData("\\\\server\\share\\evil.txt", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("evil|name.txt", false)]
    [InlineData("evil\nname.txt", false)]
    public void IsSafeEntryName_Cases(string name, bool expected)
    {
        Assert.Equal(expected, ArchiveSafety.IsSafeEntryName(name));
    }

    // ===== CheckBomb =====

    [Fact]
    public void CheckBomb_NormalFile_NoComplaint()
    {
        Assert.Null(ArchiveSafety.CheckBomb(1024, 800)); // коэффициент ~1.3
    }

    [Fact]
    public void CheckBomb_SizeLimitExceeded_Reports()
    {
        var limits = new ArchiveLimits { MaxDecompressedBytes = 1000, MaxCompressionRatio = int.MaxValue };
        var reason = ArchiveSafety.CheckBomb(2000, 500, limits);
        Assert.NotNull(reason);
        Assert.Contains("zip-bomb", reason);
    }

    [Fact]
    public void CheckBomb_RatioLimitExceeded_Reports()
    {
        var reason = ArchiveSafety.CheckBomb(1_000_000, 5000); // 200:1 > 100:1
        Assert.NotNull(reason);
        Assert.Contains("200:1", reason);
    }

    [Fact]
    public void CheckBomb_SmallCompressed_IgnoresRatio()
    {
        // Мелкие сжатые данные (<512 байт) — коэффициент не оцениваем
        Assert.Null(ArchiveSafety.CheckBomb(10_000, 64));
    }

    [Fact]
    public void CheckBomb_Unlimited_NeverReports()
    {
        Assert.Null(ArchiveSafety.CheckBomb(long.MaxValue / 2, 1, ArchiveLimits.Unlimited));
    }

    // ===== IsUnderDestination =====

    [Fact]
    public void IsUnderDestination_RelativeEntry_True()
    {
        Assert.True(ArchiveSafety.IsUnderDestination(_dir, "sub/file.txt"));
    }

    [Fact]
    public void IsUnderDestination_TraversalEntry_False()
    {
        Assert.False(ArchiveSafety.IsUnderDestination(_dir, "../file.txt"));
        Assert.False(ArchiveSafety.IsUnderDestination(_dir, "sub/../../file.txt"));
    }

    [Fact]
    public void IsUnderDestination_AbsoluteEntry_False()
    {
        Assert.False(ArchiveSafety.IsUnderDestination(_dir, "/etc/passwd"));
    }

    // ===== интеграция с ZipArchiveProvider =====

    private string CreateZip(string name, Action<ZipArchive> build)
    {
        var path = Path.Combine(_dir, name);
        using var stream = File.Open(path, FileMode.Create, FileAccess.Write);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        build(zip);
        return path;
    }

    [Fact]
    public void Extract_ZipSlipEntry_Throws()
    {
        var zipPath = CreateZip("slip.zip", zip =>
        {
            var entry = zip.CreateEntry("../evil.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("плохой файл");
        });

        var provider = new ZipArchiveProvider();
        var target = Path.Combine(_dir, "out");
        Directory.CreateDirectory(target);
        Assert.Throws<InvalidDataException>(
            () => provider.Extract(zipPath, "../evil.txt", target, overwrite: true));
        Assert.False(File.Exists(Path.Combine(_dir, "evil.txt")));
    }

    [Fact]
    public void Extract_ZipBomb_Throws()
    {
        // Высоко сжимаемое содержимое: 1 МБ нулей → коэффициент >> 100:1
        var payload = new byte[1024 * 1024];
        var zipPath = CreateZip("bomb.zip", zip =>
        {
            var entry = zip.CreateEntry("bomb.bin");
            using var stream = entry.Open();
            stream.Write(payload);
        });

        var provider = new ZipArchiveProvider();
        var target = Path.Combine(_dir, "out2");
        Directory.CreateDirectory(target);
        Assert.Throws<InvalidDataException>(
            () => provider.Extract(zipPath, "bomb.bin", target, overwrite: true));
    }

    [Fact]
    public void Extract_NormalZip_StillWorks()
    {
        var zipPath = CreateZip("ok.zip", zip =>
        {
            var entry = zip.CreateEntry("sub/f.txt");
            using var writer = new StreamWriter(entry.Open());
            writer.Write("нормальные данные");
        });

        var provider = new ZipArchiveProvider();
        var target = Path.Combine(_dir, "out3");
        var count = provider.Extract(zipPath, "sub/f.txt", target, overwrite: true);
        Assert.Equal(1, count);
        Assert.Equal("нормальные данные", File.ReadAllText(Path.Combine(target, "sub", "f.txt"), Encoding.UTF8));
    }

    [Fact]
    public void Extract_UnlimitedLimits_BombPasses()
    {
        var payload = new byte[1024 * 1024];
        var zipPath = CreateZip("bomb2.zip", zip =>
        {
            var entry = zip.CreateEntry("bomb.bin");
            using var stream = entry.Open();
            stream.Write(payload);
        });

        var provider = new ZipArchiveProvider { Limits = ArchiveLimits.Unlimited };
        var target = Path.Combine(_dir, "out4");
        Directory.CreateDirectory(target);
        Assert.Equal(1, provider.Extract(zipPath, "bomb.bin", target, overwrite: true));
    }
}