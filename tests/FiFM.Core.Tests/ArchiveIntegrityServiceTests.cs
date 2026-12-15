using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты ARC-06: тест целостности архива.</summary>
public class ArchiveIntegrityServiceTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    private static string CreateTempDir()
    {
        var path = Path.Combine(Path.GetTempPath(), "fifm_integrity_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private string CreateZip(string name, params (string EntryName, string Content)[] entries)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entryName, content) in entries)
        {
            var entry = zip.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write(content);
        }
        return path;
    }

    [Fact]
    public void Test_IntactArchive_IsIntact()
    {
        var zip = CreateZip("good.zip", ("a.txt", "первый"), ("dir/b.txt", "второй"));

        var result = new ArchiveIntegrityService().Test(zip);

        Assert.True(result.IsIntact);
        Assert.Equal(2, result.EntriesChecked);
        Assert.Empty(result.Errors);
        Assert.True(result.BytesChecked > 0);
    }

    [Fact]
    public void Test_CorruptedBody_Detected()
    {
        var zip = CreateZip("bad.zip", ("a.txt", new string('x', 100_000)));

        // Повреждаем тело сжатого потока (заголовок/центральная директория не трогаем)
        var bytes = File.ReadAllBytes(zip);
        // Находим начало сжатых данных после сигнатуры local file header «PK\x03\x04»
        int bodyStart = -1;
        for (int i = 0; i < bytes.Length - 4; i++)
            if (bytes[i] == 0x50 && bytes[i + 1] == 0x4B && bytes[i + 2] == 0x03 && bytes[i + 3] == 0x04)
            { bodyStart = i + 30 + bytes[i + 26] + bytes[i + 27]; break; }
        Assert.True(bodyStart > 0);
        // Портим середину сжатого потока
        for (int i = bodyStart + 10; i < bodyStart + 50 && i < bytes.Length; i++)
            bytes[i] ^= 0xFF;
        var corrupted = Path.Combine(_dir, "bad_corrupt.zip");
        File.WriteAllBytes(corrupted, bytes);

        var result = new ArchiveIntegrityService().Test(corrupted);

        Assert.False(result.IsIntact);
        Assert.Contains(result.Errors, e => e.Contains("a.txt"));
    }

    [Fact]
    public void Test_MissingArchive_Fails()
    {
        var result = new ArchiveIntegrityService().Test(Path.Combine(_dir, "ghost.zip"));

        Assert.False(result.IsIntact);
        Assert.Contains("Не удалось открыть архив", result.Errors[0]);
    }

    [Fact]
    public void Test_NotAnArchive_Fails()
    {
        var plain = Path.Combine(_dir, "plain.txt");
        File.WriteAllText(plain, "не архив", Encoding.UTF8);

        var result = new ArchiveIntegrityService().Test(plain);

        Assert.False(result.IsIntact);
    }

    [Fact]
    public void Test_ReportsProgress()
    {
        var zip = CreateZip("prog.zip", ("a.txt", "x"), ("b.txt", "y"));
        var reports = new List<TransferProgress>();
        var progress = new Progress<TransferProgress>(p => reports.Add(p));

        var result = new ArchiveIntegrityService().Test(zip, progress);

        SpinWait.SpinUntil(() => reports.Count >= 2, TimeSpan.FromSeconds(2));
        Assert.True(result.IsIntact);
        Assert.Equal(2, reports[^1].Total);
    }

    [Fact]
    public void QuickTest_IntactArchive_True()
    {
        var zip = CreateZip("quick_good.zip", ("a.txt", "x"));
        Assert.True(new ArchiveIntegrityService().QuickTest(zip));
    }

    [Fact]
    public void QuickTest_TruncatedArchive_False()
    {
        var zip = CreateZip("quick_bad.zip", ("a.txt", "x"));
        // Обрываем файл: центральная директория теряется
        var bytes = File.ReadAllBytes(zip);
        File.WriteAllBytes(Path.Combine(_dir, "quick_trunc.zip"), bytes[..(bytes.Length / 2)]);

        Assert.False(new ArchiveIntegrityService().QuickTest(Path.Combine(_dir, "quick_trunc.zip")));
    }

    [Fact]
    public void Test_EmptyArchive_IsIntact()
    {
        var zip = CreateZip("empty.zip");

        var result = new ArchiveIntegrityService().Test(zip);

        Assert.True(result.IsIntact);
        Assert.Equal(0, result.EntriesChecked);
    }

    [Fact]
    public void Test_DirectoriesSkipped()
    {
        var path = Path.Combine(_dir, "withdir.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            zip.CreateEntry("folder/");
            var e = zip.CreateEntry("folder/f.txt");
            using var w = new StreamWriter(e.Open());
            w.Write("данные");
        }

        var result = new ArchiveIntegrityService().Test(path);

        Assert.True(result.IsIntact);
        Assert.Equal(1, result.EntriesChecked); // только файл
    }
}