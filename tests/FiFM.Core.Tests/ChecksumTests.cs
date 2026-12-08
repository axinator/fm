using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты этапа 17 — контрольные суммы (аналог TC Checksum Files):
/// MD5/SHA1/SHA256 на эталонных векторах, генерация и разбор
/// md5-списков формата «hash  путь», проверка файлов по списку.
/// </summary>
public class ChecksumTests
{
    private readonly ChecksumService _service = new();

    [Fact]
    public void HashFile_Md5_KnownVector()
    {
        var dir = CreateTempDir();
        try
        {
            var file = Path.Combine(dir, "empty.txt");
            File.WriteAllBytes(file, []);
            // Эталонный MD5 пустого файла
            Assert.Equal("d41d8cd98f00b204e9800998ecf8427e", _service.HashFile(file, ChecksumAlgorithm.Md5));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void HashFile_Sha256_KnownVector()
    {
        var dir = CreateTempDir();
        try
        {
            var file = Path.Combine(dir, "abc.txt");
            File.WriteAllText(file, "abc");
            // Эталонный SHA-256 строки "abc"
            Assert.Equal(
                "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
                _service.HashFile(file, ChecksumAlgorithm.Sha256));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void HashFile_Sha1_KnownVector()
    {
        var dir = CreateTempDir();
        try
        {
            var file = Path.Combine(dir, "abc.txt");
            File.WriteAllText(file, "abc");
            // Эталонный SHA-1 строки "abc"
            Assert.Equal(
                "a9993e364706816aba3e25717850c26c9cd0d89d",
                _service.HashFile(file, ChecksumAlgorithm.Sha1));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void HashFile_LargeFile_MatchesStreamHash()
    {
        var dir = CreateTempDir();
        try
        {
            var file = Path.Combine(dir, "big.bin");
            var random = new Random(42);
            var data = new byte[1024 * 1024];
            random.NextBytes(data);
            File.WriteAllBytes(file, data);

            using var sha = System.Security.Cryptography.SHA256.Create();
            using var fs = File.OpenRead(file);
            var expected = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();

            Assert.Equal(expected, _service.HashFile(file, ChecksumAlgorithm.Sha256));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void HashFile_Missing_Throws()
    {
        Assert.Throws<FileNotFoundException>(() => _service.HashFile("/no/such/file.bin", ChecksumAlgorithm.Md5));
    }

    [Fact]
    public void GenerateList_Format()
    {
        var dir = CreateTempDir();
        try
        {
            var a = Path.Combine(dir, "a.txt");
            var b = Path.Combine(dir, "b.txt");
            File.WriteAllText(a, "A");
            File.WriteAllText(b, "B");

            var list = _service.GenerateList([a, b], ChecksumAlgorithm.Md5);
            var lines = list.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            // Формат: «хеш  путь» (два пробела)
            Assert.Matches(@"^[0-9a-f]{32}  .+$", lines[0]);
            Assert.True(lines[0].Contains(a, StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("d41d8cd98f00b204e9800998ecf8427e  file.txt", true)]
    [InlineData("d41d8cd98f00b204e9800998ecf8427e *file.txt", true)]   // бинарный режим md5sum
    [InlineData("D41D8CD98F00B204E9800998ECF8427E  file.txt", true)]   // регистр не важен
    [InlineData("  ", false)]                                          // пустая
    [InlineData("notahash  file.txt", false)]                          // не hex
    [InlineData("zzzz  file.txt", false)]                              // не hex-символы
    [InlineData("abc  file.txt", false)]                               // слишком короткий
    [InlineData("abc", false)]                                         // без пути
    public void ParseLine_Variants(string line, bool expectedParsed)
    {
        var parsed = ChecksumService.ParseLine(line);
        Assert.Equal(expectedParsed, parsed is not null);
    }

    [Fact]
    public void ParseLine_PathWithSpaces()
    {
        var parsed = ChecksumService.ParseLine("d41d8cd98f00b204e9800998ecf8427e  my file (copy).txt");
        Assert.NotNull(parsed);
        Assert.Equal("my file (copy).txt", parsed.Value.Path);
    }

    [Fact]
    public void VerifyList_AllOk()
    {
        var dir = CreateTempDir();
        try
        {
            var a = Path.Combine(dir, "a.txt");
            File.WriteAllText(a, "A");
            var hash = _service.HashFile(a, ChecksumAlgorithm.Md5);

            var list = $"{hash}  a.txt";
            var results = _service.VerifyList(list, ChecksumAlgorithm.Md5, baseDir: dir);

            Assert.Single(results);
            Assert.Equal(ChecksumStatus.Ok, results[0].Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyList_Mismatch()
    {
        var dir = CreateTempDir();
        try
        {
            var a = Path.Combine(dir, "a.txt");
            File.WriteAllText(a, "изменён");
            var list = "d41d8cd98f00b204e9800998ecf8427e  a.txt"; // сумма пустого файла

            var results = _service.VerifyList(list, ChecksumAlgorithm.Md5, baseDir: dir);

            Assert.Single(results);
            Assert.Equal(ChecksumStatus.Mismatch, results[0].Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyList_MissingFile()
    {
        var dir = CreateTempDir();
        try
        {
            var list = "d41d8cd98f00b204e9800998ecf8427e  absent.txt";
            var results = _service.VerifyList(list, ChecksumAlgorithm.Md5, baseDir: dir);

            Assert.Single(results);
            Assert.Equal(ChecksumStatus.Missing, results[0].Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void VerifyList_SkipsGarbageLines_MixedWithWindowsNewlines()
    {
        var dir = CreateTempDir();
        try
        {
            var a = Path.Combine(dir, "a.txt");
            File.WriteAllText(a, "A");
            var hash = _service.HashFile(a, ChecksumAlgorithm.Md5);

            var list = $"мусор\r\n{hash}  a.txt\r\n\r\n";
            var results = _service.VerifyList(list, ChecksumAlgorithm.Md5, baseDir: dir);

            Assert.Single(results);
            Assert.Equal(ChecksumStatus.Ok, results[0].Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Verify_Sha256_AbsentIsMissing_NotError()
    {
        var result = _service.Verify("/no/such/file", ChecksumAlgorithm.Sha256, "abc");
        Assert.Equal(ChecksumStatus.Missing, result.Status);
    }

    [Fact]
    public void HashFile_ViaInMemoryFileSystem_РаботаетБезРеальнойФС()
    {
        // VFS-01: сервис контрольных сумм работает через IFileSystem,
        // значит может хешировать файлы виртуальной ФС без System.IO.
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/docs");
        fs.WriteAllText("/docs/report.txt", "hello");

        var service = new ChecksumService(fs);
        // Эталонный MD5 строки "hello"
        Assert.Equal("5d41402abc4b2a76b9719d911017c592", service.HashFile("/docs/report.txt", ChecksumAlgorithm.Md5));
    }

    [Fact]
    public void VerifyList_ViaInMemoryFileSystem_ОтносительныеПути()
    {
        // Проверка списка «hash  путь» на виртуальной ФС, baseDir разрешает относительный путь.
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/docs");
        fs.WriteAllText("/docs/a.txt", "abc");

        var service = new ChecksumService(fs);
        var list = "900150983cd24fb0d6963f7d28e17f72  a.txt"; // md5("abc")
        var results = service.VerifyList(list, ChecksumAlgorithm.Md5, baseDir: "/docs");

        var single = Assert.Single(results);
        Assert.Equal(ChecksumStatus.Ok, single.Status);
    }
    /// <summary>Создаёт временный каталог с уникальным именем.</summary>
    private static string CreateTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fifm_checksum_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}