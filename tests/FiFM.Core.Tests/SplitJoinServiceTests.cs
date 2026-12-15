using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class SplitJoinServiceTests
{
    private static (IFileSystem fs, string dir) CreateFs()
    {
        var fs = new InMemoryFileSystem();
        var dir = "/split";
        fs.CreateDirectory(dir);
        return (fs, dir);
    }

    private static void SeedFile(IFileSystem fs, string path, byte[] data) => fs.WriteAllBytes(path, data);

    [Fact]
    public void Split_SmallFile_SinglePart()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/src.bin";
        SeedFile(fs, file, new byte[100]);

        var result = new SplitJoinService(fs).Split(file, dir + "/parts", chunkSize: 1024);

        Assert.True(result.Succeeded);
        Assert.Equal(1, result.PartsCreated);
        Assert.NotNull(result.SourceHash);
    }

    [Fact]
    public void Split_MultipleParts_CorrectSizes()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/src.bin";
        SeedFile(fs, file, new byte[250]); // 3 части: 100 + 100 + 50

        var result = new SplitJoinService(fs).Split(file, dir + "/parts", chunkSize: 100);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.PartsCreated);
        var parts = fs.ListDirectory(dir + "/parts", new DirectoryListOptions()).OrderBy(e => e.Name).ToList();
        Assert.Equal(3, parts.Count);
        Assert.Equal(100, parts[0].Size);
        Assert.Equal(100, parts[1].Size);
        Assert.Equal(50, parts[2].Size);
    }

    [Fact]
    public void Split_EmptyFile_FailsWithMessage()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/empty.bin";
        SeedFile(fs, file, Array.Empty<byte>());

        var result = new SplitJoinService(fs).Split(file, dir + "/parts", chunkSize: 10);

        Assert.False(result.Succeeded);
        Assert.Contains("пуст", result.Errors[0]);
    }

    [Fact]
    public void Split_MissingFile_Throws()
    {
        var (fs, dir) = CreateFs();
        Assert.Throws<FileNotFoundException>(() =>
            new SplitJoinService(fs).Split(dir + "/ghost.bin", dir));
    }

    [Fact]
    public void Split_ZeroChunkSize_Throws()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/src.bin";
        SeedFile(fs, file, new byte[10]);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SplitJoinService(fs).Split(file, dir, chunkSize: 0));
    }

    [Fact]
    public void Split_Join_RoundTrip()
    {
        var (fs, dir) = CreateFs();
        var rnd = new Random(42);
        var data = new byte[1000];
        rnd.NextBytes(data);
        var file = dir + "/src.bin";
        SeedFile(fs, file, data);

        var splitter = new SplitJoinService(fs);
        var split = splitter.Split(file, dir + "/parts", chunkSize: 333);
        Assert.True(split.Succeeded);

        var parts = fs.ListDirectory(dir + "/parts", new DirectoryListOptions())
            .OrderBy(e => e.Name).Select(e => e.FullPath).ToList();
        var joined = dir + "/joined.bin";
        var join = splitter.Join(parts, joined, expectedHash: split.SourceHash);

        Assert.True(join.Succeeded);
        Assert.Equal(data, fs.ReadAllBytes(joined));
    }

    [Fact]
    public void Join_HashMismatch_Fails()
    {
        var (fs, dir) = CreateFs();
        var part = dir + "/part_000";
        SeedFile(fs, part, new byte[] { 1, 2, 3 });

        var result = new SplitJoinService(fs).Join(new[] { part }, dir + "/out.bin",
            expectedHash: new string('a', 64));

        Assert.False(result.Succeeded);
        Assert.Contains("Хеш не совпадает", result.Errors[0]);
    }

    [Fact]
    public void Join_ExistingDest_WithoutOverwrite_Fails()
    {
        var (fs, dir) = CreateFs();
        var part = dir + "/part_000";
        SeedFile(fs, part, new byte[] { 1 });
        SeedFile(fs, dir + "/out.bin", new byte[] { 9 });

        var result = new SplitJoinService(fs).Join(new[] { part }, dir + "/out.bin");

        Assert.False(result.Succeeded);
        Assert.Contains("уже существует", result.Errors[0]);
    }

    [Fact]
    public void Join_ExistingDest_WithOverwrite_Succeeds()
    {
        var (fs, dir) = CreateFs();
        var part = dir + "/part_000";
        SeedFile(fs, part, new byte[] { 7 });
        SeedFile(fs, dir + "/out.bin", new byte[] { 9 });

        var result = new SplitJoinService(fs).Join(new[] { part }, dir + "/out.bin", overwrite: true);

        Assert.True(result.Succeeded);
        Assert.Equal(new byte[] { 7 }, fs.ReadAllBytes(dir + "/out.bin"));
    }

    [Fact]
    public void Join_MissingPart_Fails()
    {
        var (fs, dir) = CreateFs();
        var result = new SplitJoinService(fs).Join(new[] { dir + "/ghost" }, dir + "/out.bin");
        Assert.False(result.Succeeded);
        Assert.Contains("не найдена", result.Errors[0]);
    }

    [Fact]
    public void Join_EmptyPartsList_Fails()
    {
        var (fs, dir) = CreateFs();
        var result = new SplitJoinService(fs).Join(Array.Empty<string>(), dir + "/out.bin");
        Assert.False(result.Succeeded);
    }

    [Fact]
    public void ComputeHash_KnownVector()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/abc.txt";
        SeedFile(fs, file, System.Text.Encoding.ASCII.GetBytes("abc"));
        // SHA-256("abc") = ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            new SplitJoinService(fs).ComputeHash(file));
    }

    [Fact]
    public void Split_ReportsProgress()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/src.bin";
        SeedFile(fs, file, new byte[200]);
        var reports = new List<TransferProgress>();
        var progress = new Progress<TransferProgress>(p => reports.Add(p));

        var result = new SplitJoinService(fs).Split(file, dir + "/parts", chunkSize: 100, progress: progress);

        // Progress<T> асинхронен — ждём доставки
        SpinWait.SpinUntil(() => reports.Count >= 2, TimeSpan.FromSeconds(2));
        Assert.True(result.Succeeded);
        Assert.Equal(200, reports[^1].Total);
    }
}