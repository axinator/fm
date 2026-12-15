using FiFM.Core.Archives;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты <see cref="EncryptedArchiveService"/> (ARC-04): шифрование AES-256.</summary>
public sealed class EncryptedArchiveServiceTests : IDisposable
{
    private readonly string _dir = CreateTempDir();

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm-enc-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private string WriteSource(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, Encoding.UTF8);
        return path;
    }

    [Fact]
    public void Create_ThenExtract_RoundTrip()
    {
        var fs = new RealFileSystem();
        var src = WriteSource("data.txt", "секретное содержимое");
        var archive = Path.Combine(_dir, "secret.fifa");
        var outDir = Path.Combine(_dir, "out");

        var svc = new EncryptedArchiveService(fs);
        var packed = svc.Create(archive, [src], "пароль123");
        Assert.Equal(1, packed);

        var extracted = svc.Extract(archive, outDir, "пароль123");
        Assert.Equal(1, extracted);
        Assert.Equal("секретное содержимое", File.ReadAllText(Path.Combine(outDir, "data.txt"), Encoding.UTF8));
    }

    [Fact]
    public void Archive_Entries_AreEncrypted_NotPlainText()
    {
        var fs = new RealFileSystem();
        var src = WriteSource("plain.txt", "ОТКРЫТЫЙ ТЕКСТ");
        var archive = Path.Combine(_dir, "hidden.fifa");

        var svc = new EncryptedArchiveService(fs);
        svc.Create(archive, [src], "секрет");

        // Обычный ZIP-просмотрщик видит только манифест и .enc-запись; открытого текста нет
        using var zipStream = new MemoryStream(fs.ReadAllBytes(archive));
        using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read);
        Assert.Contains(zip.Entries, e => e.FullName == "fifm-manifest.json");
        var encEntry = Assert.Single(zip.Entries, e => e.FullName.EndsWith(".enc", StringComparison.Ordinal));
        using var reader = new StreamReader(encEntry.Open(), Encoding.UTF8);
        Assert.DoesNotContain("ОТКРЫТЫЙ ТЕКСТ", reader.ReadToEnd());
    }

    [Fact]
    public void WrongPassword_VerifyReturnsFalse_ExtractThrows()
    {
        var fs = new RealFileSystem();
        var src = WriteSource("a.txt", "данные");
        var archive = Path.Combine(_dir, "pw.fifa");

        var svc = new EncryptedArchiveService(fs);
        svc.Create(archive, [src], "правильный");

        Assert.True(svc.VerifyPassword(archive, "правильный"));
        Assert.False(svc.VerifyPassword(archive, "неправильный"));
        Assert.Throws<UnauthorizedAccessException>(() =>
            svc.Extract(archive, Path.Combine(_dir, "o"), "неправильный"));
    }

    [Fact]
    public void Create_EmptyPassword_Throws()
    {
        var svc = new EncryptedArchiveService(new RealFileSystem());
        Assert.Throws<ArgumentException>(() =>
            svc.Create(Path.Combine(_dir, "x.fifa"), [], ""));
    }

    [Fact]
    public void Create_ExistingArchive_Throws_UnlessOverwrite()
    {
        var fs = new RealFileSystem();
        var src = WriteSource("a.txt", "данные");
        var archive = Path.Combine(_dir, "exists.fifa");

        var svc = new EncryptedArchiveService(fs);
        svc.Create(archive, [src], "pw");
        Assert.Throws<IOException>(() => svc.Create(archive, [src], "pw"));
        Assert.Equal(1, svc.Create(archive, [src], "pw", overwrite: true));
    }

    [Fact]
    public void Extract_NotAnFifaArchive_Throws()
    {
        var fs = new RealFileSystem();
        var archive = Path.Combine(_dir, "not.fifa");
        fs.WriteAllBytes(archive, Encoding.UTF8.GetBytes("просто текст"));

        var svc = new EncryptedArchiveService(fs);
        Assert.Throws<InvalidDataException>(() =>
            svc.Extract(archive, Path.Combine(_dir, "o"), "pw"));
    }

    [Fact]
    public void Directory_Source_Recursive_WithRelativeNames()
    {
        var fs = new RealFileSystem();
        var rootDir = Path.Combine(_dir, "root");
        WriteSource(Path.Join(rootDir, "b.txt"), "B");
        WriteSource(Path.Join(rootDir, "sub", "c.txt"), "C");
        var archive = Path.Combine(_dir, "dir.fifa");
        var outDir = Path.Combine(_dir, "out2");

        var svc = new EncryptedArchiveService(fs);
        var packed = svc.Create(archive, [rootDir], "pw");
        Assert.Equal(2, packed);

        var extracted = svc.Extract(archive, outDir, "pw");
        Assert.Equal(2, extracted);
        Assert.Equal("B", File.ReadAllText(Path.Combine(outDir, "root", "b.txt"), Encoding.UTF8));
        Assert.Equal("C", File.ReadAllText(Path.Combine(outDir, "root", "sub", "c.txt"), Encoding.UTF8));
    }

    [Fact]
    public void LargeFile_MultiBlock_RoundTrip()
    {
        var fs = new RealFileSystem();
        var content = new string('x', 1024 * 1024 + 37); // не кратен блоку 16
        var src = WriteSource("big.bin", content);
        var archive = Path.Combine(_dir, "big.fifa");
        var outDir = Path.Combine(_dir, "out3");

        var svc = new EncryptedArchiveService(fs);
        svc.Create(archive, [src], "pw");
        svc.Extract(archive, outDir, "pw");

        Assert.Equal(content, File.ReadAllText(Path.Combine(outDir, "big.bin"), Encoding.UTF8));
    }

    [Fact]
    public void EmptyFile_RoundTrip()
    {
        var fs = new RealFileSystem();
        var src = WriteSource("empty.txt", "");
        var archive = Path.Combine(_dir, "empty.fifa");
        var outDir = Path.Combine(_dir, "out4");

        var svc = new EncryptedArchiveService(fs);
        svc.Create(archive, [src], "pw");
        svc.Extract(archive, outDir, "pw");

        Assert.Equal("", File.ReadAllText(Path.Combine(outDir, "empty.txt"), Encoding.UTF8));
    }

    [Fact]
    public void MissingSource_Throws()
    {
        var svc = new EncryptedArchiveService(new RealFileSystem());
        Assert.Throws<FileNotFoundException>(() =>
            svc.Create(Path.Combine(_dir, "m.fifa"), [Path.Combine(_dir, "нет.txt")], "pw"));
    }
}