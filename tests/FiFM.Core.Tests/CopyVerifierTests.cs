using System.Text;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class CopyVerifierTests
{
    [Fact]
    public void VerifyFile_IdenticalContent_ReturnsValid()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/file.txt", "identical content");
        fs.WriteAllText("/dst/file.txt", "identical content");

        var verifier = new CopyVerifier(fs);
        var result = verifier.VerifyFile("/src/file.txt", "/dst/file.txt");

        Assert.True(result.IsValid);
        Assert.Null(result.Error);
        Assert.Equal(result.SourceHash, result.DestinationHash);
    }

    [Fact]
    public void VerifyFile_DifferentContent_ReturnsInvalid()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/file.txt", "original");
        fs.WriteAllText("/dst/file.txt", "corrupted");

        var verifier = new CopyVerifier(fs);
        var result = verifier.VerifyFile("/src/file.txt", "/dst/file.txt");

        Assert.False(result.IsValid);
        Assert.NotEqual(result.SourceHash, result.DestinationHash);
    }

    [Fact]
    public void VerifyFile_MissingSource_ReturnsError()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/dst/file.txt", "data");

        var verifier = new CopyVerifier(fs);
        var result = verifier.VerifyFile("/src/missing.txt", "/dst/file.txt");

        Assert.False(result.IsValid);
        Assert.Contains("Источник не существует", result.Error);
    }

    [Fact]
    public void VerifyFile_MissingDestination_ReturnsError()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.WriteAllText("/src/file.txt", "data");

        var verifier = new CopyVerifier(fs);
        var result = verifier.VerifyFile("/src/file.txt", "/dst/missing.txt");

        Assert.False(result.IsValid);
        Assert.Contains("Приёмник не существует", result.Error);
    }

    [Fact]
    public void VerifyFile_EmptyFiles_Valid()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.CreateFile("/src/empty.txt");
        fs.CreateFile("/dst/empty.txt");

        var verifier = new CopyVerifier(fs);
        var result = verifier.VerifyFile("/src/empty.txt", "/dst/empty.txt");

        Assert.True(result.IsValid);
    }

    [Fact]
    public void VerifyFile_LargeFile_StreamedHash()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        // Файл больше 1 МБ (буфер хеширования)
        var data = Encoding.UTF8.GetBytes(new string('x', 2 * 1024 * 1024));
        fs.WriteAllBytes("/src/big.bin", data);
        fs.WriteAllBytes("/dst/big.bin", data);

        var verifier = new CopyVerifier(fs);
        var result = verifier.VerifyFile("/src/big.bin", "/dst/big.bin");

        Assert.True(result.IsValid);
    }

    [Fact]
    public void VerifyDirectory_AllFilesMatch_ReturnsAllValid()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src/a");
        fs.CreateDirectory("/src/b");
        fs.CreateDirectory("/dst/a");
        fs.CreateDirectory("/dst/b");
        fs.WriteAllText("/src/file1.txt", "one");
        fs.WriteAllText("/src/a/file2.txt", "two");
        fs.WriteAllText("/src/b/file3.txt", "three");
        fs.WriteAllText("/dst/file1.txt", "one");
        fs.WriteAllText("/dst/a/file2.txt", "two");
        fs.WriteAllText("/dst/b/file3.txt", "three");

        var verifier = new CopyVerifier(fs);
        var results = verifier.VerifyDirectory("/src", "/dst");

        Assert.Equal(3, results.Count);
        Assert.All(results, r => Assert.True(r.IsValid));
    }

    [Fact]
    public void VerifyDirectory_OneFileCorrupted_ReturnsOneInvalid()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/ok.txt", "good");
        fs.WriteAllText("/src/bad.txt", "original");
        fs.WriteAllText("/dst/ok.txt", "good");
        fs.WriteAllText("/dst/bad.txt", "corrupted");

        var verifier = new CopyVerifier(fs);
        var results = verifier.VerifyDirectory("/src", "/dst");

        Assert.Equal(2, results.Count);
        Assert.Single(results, r => r.IsValid);
        Assert.Single(results, r => !r.IsValid);
    }

    [Fact]
    public void VerifyDirectory_MissingFileInDest_ReturnsError()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/file.txt", "data");

        var verifier = new CopyVerifier(fs);
        var results = verifier.VerifyDirectory("/src", "/dst");

        Assert.Single(results);
        Assert.False(results[0].IsValid);
        Assert.Contains("Приёмник не существует", results[0].Error);
    }

    [Fact]
    public void VerifyDirectory_SourceNotDirectory_ReturnsError()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src.txt", "data");

        var verifier = new CopyVerifier(fs);
        var results = verifier.VerifyDirectory("/src.txt", "/dst");

        Assert.Single(results);
        Assert.False(results[0].IsValid);
        Assert.Contains("Источник не каталог", results[0].Error);
    }

    [Fact]
    public void Algorithm_Md5_Works()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/file.txt", "test");
        fs.WriteAllText("/dst/file.txt", "test");

        var verifier = new CopyVerifier(fs, ChecksumAlgorithm.Md5);
        var result = verifier.VerifyFile("/src/file.txt", "/dst/file.txt");

        Assert.True(result.IsValid);
        Assert.Equal(ChecksumAlgorithm.Md5, verifier.Algorithm);
    }

    [Fact]
    public void Algorithm_Sha1_Works()
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/src");
        fs.CreateDirectory("/dst");
        fs.WriteAllText("/src/file.txt", "test");
        fs.WriteAllText("/dst/file.txt", "test");

        var verifier = new CopyVerifier(fs, ChecksumAlgorithm.Sha1);
        var result = verifier.VerifyFile("/src/file.txt", "/dst/file.txt");

        Assert.True(result.IsValid);
    }

    [Fact]
    public void VerifyFile_CrossFileSystem_ComparesHashes()
    {
        var source = new InMemoryFileSystem();
        source.CreateDirectory("/src");
        source.WriteAllText("/src/file.txt", "shared");

        var dest = new InMemoryFileSystem();
        dest.CreateDirectory("/dst");
        dest.WriteAllText("/dst/file.txt", "shared");

        // Верификатор может работать с одним IFileSystem; здесь имитируем через composite
        var composite = new VirtualFolderFileSystem([
            new("S", source, "/src"),
            new("D", dest, "/dst"),
        ]);

        var verifier = new CopyVerifier(composite);
        var result = verifier.VerifyFile("/S/file.txt", "/D/file.txt");

        Assert.True(result.IsValid);
    }
}