namespace FiFM.Core.Remote;

/// <summary>Провайдер FTP/FTPS (библиотека FluentFTP).</summary>
public sealed class FtpFsProvider : IFsProvider
{
    /// <inheritdoc/>
    public string Name => "FTP/FTPS";

    /// <inheritdoc/>
    public bool CanHandle(FsProtocol protocol) =>
        protocol is FsProtocol.Ftp or FsProtocol.Ftps;

    /// <inheritdoc/>
    public IFileSystem Connect(FsConnection connection) => new FtpFileSystem(connection);
}

/// <summary>Провайдер SFTP (библиотека SSH.NET).</summary>
public sealed class SftpFsProvider : IFsProvider
{
    /// <inheritdoc/>
    public string Name => "SFTP";

    /// <inheritdoc/>
    public bool CanHandle(FsProtocol protocol) => protocol == FsProtocol.Sftp;

    /// <inheritdoc/>
    public IFileSystem Connect(FsConnection connection) => new SftpFileSystem(connection);
}

/// <summary>Провайдер WebDAV/WebDAVS (HTTP-методы RFC 4918 поверх HttpClient).</summary>
public sealed class WebDavFsProvider : IFsProvider
{
    /// <inheritdoc/>
    public string Name => "WebDAV";

    /// <inheritdoc/>
    public bool CanHandle(FsProtocol protocol) =>
        protocol is FsProtocol.WebDav or FsProtocol.WebDavs;

    /// <inheritdoc/>
    public IFileSystem Connect(FsConnection connection) => new WebDavFileSystem(connection);
}

/// <summary>Провайдер SMB/CIFS (UNC-пути на Windows).</summary>
public sealed class SmbFsProvider : IFsProvider
{
    /// <inheritdoc/>
    public string Name => "SMB";

    /// <inheritdoc/>
    public bool CanHandle(FsProtocol protocol) => protocol == FsProtocol.Smb;

    /// <inheritdoc/>
    public IFileSystem Connect(FsConnection connection) => new SmbFileSystem(connection);
}

/// <summary>Провайдер Amazon S3 и совместимых объектных хранилищ (SigV4 поверх HttpClient).</summary>
public sealed class S3FsProvider : IFsProvider
{
    /// <inheritdoc/>
    public string Name => "S3";

    /// <inheritdoc/>
    public bool CanHandle(FsProtocol protocol) => protocol == FsProtocol.S3;

    /// <inheritdoc/>
    public IFileSystem Connect(FsConnection connection) => new S3FileSystem(connection);
}