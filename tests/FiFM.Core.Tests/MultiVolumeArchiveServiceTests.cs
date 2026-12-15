using FiFM.Core.Archives;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты многотомных архивов <see cref="MultiVolumeArchiveService"/> (ARC-05).</summary>
public sealed class MultiVolumeArchiveServiceTests : IDisposable
{
    private readonly string _dir;

    public MultiVolumeArchiveServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "fifm-mva-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* ignore */ }
    }

    private string MakeFile(string name, int size = 1024)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = new byte[size];
        new Random(42).NextBytes(data);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static MultiVolumeArchiveService NewService() =>
        new(new SplitJoinService(new RealFileSystem()));

    [Fact]
    public void Create_ThenExtract_RoundTrip()
    {
        var file1 = MakeFile("a.txt");
        var file2 = Path.Combine(_dir, "b.txt");
        File.WriteAllText(file2, "второй");

        var archive = Path.Combine(_dir, "bundle.zip");
        var svc = NewService();
        var manifestPath = svc.Create(archive, new[] { file1, file2 }, volumeSize: 600);

        Assert.True(File.Exists(manifestPath));
        Assert.False(File.Exists(archive + ".tmp.zip")); // временный архив удалён

        var volumes = svc.ListVolumes(archive);
        Assert.True(volumes.Count >= 2);
        foreach (var v in volumes) Assert.True(File.Exists(v));

        var dest = Path.Combine(_dir, "out");
        int count = svc.Extract(archive, dest, overwrite: true);
        Assert.True(count >= 2);
        Assert.True(File.Exists(Path.Combine(dest, "a.txt")));
        Assert.True(File.Exists(Path.Combine(dest, "b.txt")));
        Assert.Equal("второй", File.ReadAllText(Path.Combine(dest, "b.txt")));
    }

    [Fact]
    public void Create_SmallVolume_MoreVolumes()
    {
        var file = MakeFile("big.bin", 5000);
        var archive = Path.Combine(_dir, "big.zip");
        var svc = NewService();
        svc.Create(archive, new[] { file }, volumeSize: 512);
        var volumes = svc.ListVolumes(archive);
        Assert.True(volumes.Count >= 5);
    }

    [Fact]
    public void Create_ExistingManifest_Throws_UnlessOverwrite()
    {
        var file = MakeFile("x.txt");
        var archive = Path.Combine(_dir, "x.zip");
        var svc = NewService();
        svc.Create(archive, new[] { file }, volumeSize: 4096);
        Assert.Throws<IOException>(() => svc.Create(archive, new[] { file }, volumeSize: 4096));
        // с overwrite — без исключения
        svc.Create(archive, new[] { file }, volumeSize: 4096, overwrite: true);
    }

    [Fact]
    public void Create_InvalidVolumeSize_Throws()
    {
        var file = MakeFile("x.txt");
        var svc = NewService();
        Assert.Throws<ArgumentOutOfRangeException>(
            () => svc.Create(Path.Combine(_dir, "x.zip"), new[] { file }, volumeSize: 0));
    }

    [Fact]
    public void Extract_MissingVolume_Throws()
    {
        var file = MakeFile("x.txt");
        var archive = Path.Combine(_dir, "x.zip");
        var svc = NewService();
        svc.Create(archive, new[] { file }, volumeSize: 4096);
        var volumes = svc.ListVolumes(archive);
        File.Delete(volumes[0]);
        Assert.Throws<FileNotFoundException>(
            () => svc.Extract(archive, Path.Combine(_dir, "out")));
    }

    [Fact]
    public void Extract_NoManifest_Throws()
    {
        var svc = NewService();
        Assert.Throws<FileNotFoundException>(
            () => svc.Extract(Path.Combine(_dir, "nope.zip"), Path.Combine(_dir, "out")));
    }

    [Fact]
    public void Extract_CorruptedVolume_HashMismatch_Throws()
    {
        var file = MakeFile("x.txt", 8000);
        var archive = Path.Combine(_dir, "x.zip");
        var svc = NewService();
        svc.Create(archive, new[] { file }, volumeSize: 2048);
        // Портим первый том — хеш склейки не совпадёт
        var volumes = svc.ListVolumes(archive);
        var bytes = File.ReadAllBytes(volumes[0]);
        bytes[0] ^= 0xFF;
        File.WriteAllBytes(volumes[0], bytes);
        Assert.Throws<InvalidDataException>(
            () => svc.Extract(archive, Path.Combine(_dir, "out")));
    }

    [Fact]
    public void ManifestPath_DirectAndBase()
    {
        var manifest = MultiVolumeArchiveService.ManifestPath(@"C:\a\b.zip");
        Assert.Equal(@"C:\a\b.fmvol.json", manifest);
        Assert.Equal(manifest, MultiVolumeArchiveService.ManifestPath(manifest));
    }

    [Fact]
    public void Extract_ByManifestPath_Works()
    {
        var file = MakeFile("m.txt");
        var archive = Path.Combine(_dir, "m.zip");
        var svc = NewService();
        var manifestPath = svc.Create(archive, new[] { file }, volumeSize: 4096);

        var dest = Path.Combine(_dir, "out2");
        int count = svc.Extract(manifestPath, dest, overwrite: true);
        Assert.True(count >= 1);
        Assert.True(File.Exists(Path.Combine(dest, "m.txt")));
    }
}