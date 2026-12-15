namespace FiFM.Core.Remote;

/// <summary>
/// Провайдер источника файлов: устанавливает соединение и возвращает
/// реализацию <see cref="IFileSystem"/> (локальную, FTP или SFTP).
/// Единый интерфейс позволяет панелям и операциям работать с любым источником.
/// </summary>
public interface IFsProvider
{
    /// <summary>Человекочитаемое имя провайдера.</summary>
    string Name { get; }

    /// <summary>Может ли провайдер обслуживать указанный протокол.</summary>
    bool CanHandle(FsProtocol protocol);

    /// <summary>Устанавливает соединение и возвращает файловую систему.</summary>
    IFileSystem Connect(FsConnection connection);
}

/// <summary>Провайдер локальной файловой системы (обёртка над <see cref="RealFileSystem"/>).</summary>
public sealed class LocalFsProvider : IFsProvider
{
    /// <inheritdoc/>
    public string Name => "Локальный диск";

    /// <inheritdoc/>
    public bool CanHandle(FsProtocol protocol) => protocol == FsProtocol.Local;

    /// <inheritdoc/>
    public IFileSystem Connect(FsConnection connection) => new RealFileSystem();
}

/// <summary>
/// Фабрика провайдеров: выбирает провайдера по протоколу подключения
/// и создаёт соответствующую файловую систему.
/// </summary>
public sealed class FsProviderFactory
{
    private readonly IReadOnlyList<IFsProvider> _providers;

    /// <summary>Создаёт фабрику с указанными провайдерами (или стандартным набором).</summary>
    public FsProviderFactory(IEnumerable<IFsProvider>? providers = null)
    {
        _providers = (providers ?? DefaultProviders()).ToList();
    }

    /// <summary>Стандартный набор провайдеров: локальный, FTP/FTPS, SFTP, WebDAV.</summary>
    private static IEnumerable<IFsProvider> DefaultProviders()
    {
        yield return new LocalFsProvider();
        yield return new FtpFsProvider();
        yield return new SftpFsProvider();
        yield return new WebDavFsProvider();
        yield return new S3FsProvider();
        yield return new SmbFsProvider();
    }

    /// <summary>Провайдер, способный обслужить протокол; null — если нет.</summary>
    public IFsProvider? GetProvider(FsProtocol protocol) =>
        _providers.FirstOrDefault(p => p.CanHandle(protocol));

    /// <summary>Список поддерживаемых протоколов.</summary>
    public IReadOnlyList<FsProtocol> SupportedProtocols =>
        [FsProtocol.Local, FsProtocol.Ftp, FsProtocol.Ftps, FsProtocol.Sftp, FsProtocol.WebDav, FsProtocol.WebDavs, FsProtocol.S3, FsProtocol.Smb];

    /// <summary>Создаёт файловую систему по параметрам подключения.</summary>
    /// <exception cref="NotSupportedException">Протокол не поддерживается ни одним провайдером.</exception>
    public IFileSystem Connect(FsConnection connection)
    {
        var provider = GetProvider(connection.Protocol)
            ?? throw new NotSupportedException($"Протокол {connection.Protocol} не поддерживается");
        return provider.Connect(connection);
    }
}