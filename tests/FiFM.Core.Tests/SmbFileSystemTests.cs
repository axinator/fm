using FiFM.Core;
using FiFM.Core.Remote;
using System.Runtime.InteropServices;
using Xunit;

namespace FiFM.Core.Tests;

public class SmbFileSystemTests
{
    [Fact(Skip = "Тесты SMB работают только на Windows")]
    public void Constructor_InvalidPath_Throws()
    {
        var conn = new FsConnection
        {
            Protocol = FsProtocol.Smb,
            Host = "server",
            RemotePath = ""
        };
        Assert.Throws<ArgumentException>(() => new SmbFileSystem(conn));
    }

    [Fact(Skip = "Тесты SMB работают только на Windows")]
    public void Constructor_MalformedUnc_Throws()
    {
        var conn = new FsConnection
        {
            Protocol = FsProtocol.Smb,
            Host = "server",
            RemotePath = "not-a-unc"
        };
        Assert.Throws<ArgumentException>(() => new SmbFileSystem(conn));
    }

    [Fact]
    public void SupportedProtocols_IncludesSmb()
    {
        var factory = new FsProviderFactory();
        Assert.Contains(FsProtocol.Smb, factory.SupportedProtocols);
    }

    [Fact]
    public void DefaultProviders_IncludeSmb()
    {
        var factory = new FsProviderFactory();
        var provider = factory.GetProvider(FsProtocol.Smb);
        Assert.NotNull(provider);
        Assert.Equal("SMB", provider!.Name);
    }

    [Fact]
    public void DefaultPort_Smb_Is445()
    {
        Assert.Equal(445, FsConnection.DefaultPortFor(FsProtocol.Smb));
    }

    // Дополнительные тесты UNC-парсинга и маппинга путей можно добавить здесь,
    // но они требуют Windows и реальной/зафейченной SMB-структуры.
    // Пока ограничиваемся базовыми проверками регистрации провайдера.
}