using FiFM.Core;
using FiFM.Core.Remote;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты абстракции удалённых ФС: параметры подключения, стандартные порты,
/// выбор провайдера фабрикой и подключение локального источника.
/// </summary>
public class FsProviderTests
{
    [Theory]
    [InlineData(FsProtocol.Ftp, 21)]
    [InlineData(FsProtocol.Ftps, 21)]
    [InlineData(FsProtocol.Sftp, 22)]
    [InlineData(FsProtocol.Local, 0)]
    public void DefaultPort_PerProtocol(FsProtocol protocol, int expected)
    {
        Assert.Equal(expected, FsConnection.DefaultPortFor(protocol));
    }

    [Fact]
    public void EffectivePort_UsesDefaultWhenNotSet()
    {
        var conn = new FsConnection { Protocol = FsProtocol.Sftp, Port = 0 };
        Assert.Equal(22, conn.EffectivePort);
    }

    [Fact]
    public void EffectivePort_UsesExplicitWhenSet()
    {
        var conn = new FsConnection { Protocol = FsProtocol.Ftp, Port = 2121 };
        Assert.Equal(2121, conn.EffectivePort);
    }

    [Theory]
    [InlineData(FsProtocol.Local, false)]
    [InlineData(FsProtocol.Ftp, true)]
    [InlineData(FsProtocol.Ftps, true)]
    [InlineData(FsProtocol.Sftp, true)]
    public void IsRemote_OnlyLocalIsFalse(FsProtocol protocol, bool expected)
    {
        var conn = new FsConnection { Protocol = protocol };
        Assert.Equal(expected, conn.IsRemote);
    }

    [Fact]
    public void Factory_ResolvesProviderPerProtocol()
    {
        var factory = new FsProviderFactory();

        Assert.IsType<LocalFsProvider>(factory.GetProvider(FsProtocol.Local));
        Assert.IsType<FtpFsProvider>(factory.GetProvider(FsProtocol.Ftp));
        Assert.IsType<FtpFsProvider>(factory.GetProvider(FsProtocol.Ftps));
        Assert.IsType<SftpFsProvider>(factory.GetProvider(FsProtocol.Sftp));
    }

    [Fact]
    public void Factory_ConnectLocal_ReturnsRealFileSystem()
    {
        var factory = new FsProviderFactory();
        var fs = factory.Connect(new FsConnection { Protocol = FsProtocol.Local });
        Assert.IsType<RealFileSystem>(fs);
    }

    [Fact]
    public void Factory_CustomProviders_OverrideDefaults()
    {
        // Подставляем только локальный провайдер — FTP должен стать недоступен
        var factory = new FsProviderFactory([new LocalFsProvider()]);
        Assert.Null(factory.GetProvider(FsProtocol.Ftp));
        Assert.NotNull(factory.GetProvider(FsProtocol.Local));
    }

    [Fact]
    public void Factory_SupportedProtocols_ContainsAll()
    {
        var factory = new FsProviderFactory();
        Assert.Contains(FsProtocol.Local, factory.SupportedProtocols);
        Assert.Contains(FsProtocol.Ftp, factory.SupportedProtocols);
        Assert.Contains(FsProtocol.Ftps, factory.SupportedProtocols);
        Assert.Contains(FsProtocol.Sftp, factory.SupportedProtocols);
    }

    [Fact]
    public void FsConnection_Defaults()
    {
        var conn = new FsConnection();
        Assert.Equal(FsProtocol.Ftp, conn.Protocol);
        Assert.Equal("anonymous", conn.User);
        Assert.Equal("/", conn.RemotePath);
        Assert.Equal("", conn.Host);
    }
}