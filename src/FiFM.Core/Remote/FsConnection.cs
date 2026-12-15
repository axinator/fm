namespace FiFM.Core.Remote;

/// <summary>Протокол подключения к файловой системе.</summary>
public enum FsProtocol
{
    /// <summary>Локальная файловая система.</summary>
    Local,

    /// <summary>FTP (без шифрования).</summary>
    Ftp,

    /// <summary>FTPS (FTP поверх TLS).</summary>
    Ftps,

    /// <summary>SFTP (поверх SSH).</summary>
    Sftp,

    /// <summary>WebDAV (HTTP).</summary>
    WebDav,

    /// <summary>WebDAV поверх TLS (HTTPS).</summary>
    WebDavs,

    /// <summary>Amazon S3 (и совместимые: MinIO, Wasabi и т.п.) поверх HTTPS.</summary>
    S3,

    /// <summary>SMB/CIFS (Windows UNC-пути; на Windows через локальную ФС).</summary>
    Smb,
}

/// <summary>
/// Параметры подключения к источнику файлов. Используется <see cref="FsProviderFactory"/>
/// для создания соответствующей реализации <see cref="IFileSystem"/>.
/// </summary>
public sealed record FsConnection
{
    /// <summary>Протокол подключения.</summary>
    public FsProtocol Protocol { get; init; } = FsProtocol.Ftp;

    /// <summary>Хост сервера (для локальной ФС игнорируется).</summary>
    public string Host { get; init; } = "";

    /// <summary>Порт; 0 — использовать порт по умолчанию для протокола.</summary>
    public int Port { get; init; }

    /// <summary>Имя пользователя (для FTP по умолчанию anonymous).</summary>
    public string User { get; init; } = "anonymous";

    /// <summary>Пароль.</summary>
    public string Password { get; init; } = "";

    /// <summary>Начальный удалённый путь.</summary>
    public string RemotePath { get; init; } = "/";

    /// <summary>Имя бакета (S3 и совместимые хранилища).</summary>
    public string Bucket { get; init; } = "";

    /// <summary>Регион бакета для подписи AWS SigV4 (S3).</summary>
    public string Region { get; init; } = "us-east-1";

    /// <summary>
    /// Хранилище известных ключей хостов (SEC-02): при SFTP-подключении отпечаток
    /// ключа сервера сверяется с ним; null — проверка отключена (старое поведение).
    /// </summary>
    public FiFM.Core.Security.HostKeyStore? HostKeys { get; init; }

    /// <summary>Эффективный порт: указанный либо стандартный для протокола.</summary>
    public int EffectivePort => Port > 0 ? Port : DefaultPortFor(Protocol);

    /// <summary>Является ли подключение удалённым (не локальным).</summary>
    public bool IsRemote => Protocol != FsProtocol.Local;

    /// <summary>Стандартный порт протокола.</summary>
    public static int DefaultPortFor(FsProtocol protocol) => protocol switch
    {
        FsProtocol.Ftp or FsProtocol.Ftps => 21,
        FsProtocol.Sftp => 22,
        FsProtocol.WebDav => 80,
        FsProtocol.WebDavs => 443,
        FsProtocol.S3 => 443,
        FsProtocol.Smb => 445,
        _ => 0,
    };
}