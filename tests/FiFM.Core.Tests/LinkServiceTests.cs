using System.Runtime.InteropServices;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class LinkServiceTests : IDisposable
{
    private readonly string _temp = Path.Combine(Path.GetTempPath(), "fifm-links-" + Guid.NewGuid().ToString("N")[..8]);

    public LinkServiceTests()
    {
        Directory.CreateDirectory(_temp);
    }

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (Exception) { /* best effort */ }
    }

    [Fact]
    public void IsSupported_Windows()
    {
        // Тесты ссылок осмысленны только на Windows
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        Assert.True(LinkService.IsSupported);
    }

    [Fact]
    public void CreateHardLink_SharesContent()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        var target = Path.Combine(_temp, "target.txt");
        File.WriteAllText(target, "shared");
        var link = Path.Combine(_temp, "hard.txt");

        new LinkService().CreateHardLink(link, target);

        Assert.True(File.Exists(link));
        Assert.Equal("shared", File.ReadAllText(link));
        File.WriteAllText(target, "changed");
        Assert.Equal("changed", File.ReadAllText(link)); // тот же объект на диске
    }

    [Fact]
    public void CreateHardLink_MissingTarget_Throws()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        var link = Path.Combine(_temp, "hard.txt");
        Assert.Throws<FileNotFoundException>(() =>
            new LinkService().CreateHardLink(link, Path.Combine(_temp, "nope.txt")));
    }

    [Fact]
    public void CreateHardLink_ExistingLink_Throws()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        var target = Path.Combine(_temp, "target.txt");
        File.WriteAllText(target, "x");
        var link = Path.Combine(_temp, "hard.txt");
        File.WriteAllText(link, "x");

        Assert.Throws<IOException>(() => new LinkService().CreateHardLink(link, target));
    }

    [Fact]
    public void CreateJunction_Works()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        var target = Path.Combine(_temp, "dir");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "file.txt"), "inside");
        var junction = Path.Combine(_temp, "junction");

        new LinkService().CreateJunction(junction, target);

        Assert.True(Directory.Exists(junction));
        Assert.True(File.Exists(Path.Combine(junction, "file.txt")));
        Assert.True(new LinkService().IsReparsePoint(junction));
    }

    [Fact]
    public void CreateJunction_MissingTarget_Throws()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        Assert.Throws<DirectoryNotFoundException>(() =>
            new LinkService().CreateJunction(Path.Combine(_temp, "j"), Path.Combine(_temp, "no-dir")));
    }

    [Fact]
    public void CreateSymbolicLink_File_IfAllowed()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        var target = Path.Combine(_temp, "target.txt");
        File.WriteAllText(target, "sym");
        var link = Path.Combine(_temp, "sym.txt");

        try
        {
            new LinkService().CreateSymbolicLink(link, target);
        }
        catch (IOException)
        {
            // Нет прав и режима разработчика — пропускаем проверку
            return;
        }

        Assert.True(File.Exists(link));
        Assert.Equal("sym", File.ReadAllText(link));
    }

    [Fact]
    public void IsReparsePoint_NonLink_File()
    {
        var file = Path.Combine(_temp, "plain.txt");
        File.WriteAllText(file, "x");
        Assert.False(new LinkService().IsReparsePoint(file));
    }

    [Fact]
    public void IsReparsePoint_Missing_Throws()
    {
        Assert.Throws<FileNotFoundException>(() =>
            new LinkService().IsReparsePoint(Path.Combine(_temp, "ghost")));
    }

    [Fact]
    public void GetLinkInfo_NonLink_ReturnsNull()
    {
        var file = Path.Combine(_temp, "plain.txt");
        File.WriteAllText(file, "x");
        Assert.Null(new LinkService().GetLinkInfo(file));
    }
}