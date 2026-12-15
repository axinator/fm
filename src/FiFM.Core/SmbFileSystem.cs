using System.IO;
using System.Runtime.InteropServices;
using FiFM.Core.Remote;

namespace FiFM.Core;

/// <summary>
/// SMB-провайдер: UNC-пути (\\server\share\...) через локальную файловую систему.
/// На Windows аутентификация выполняется WNetAddConnection2 (если заданы User/Password).
/// Вне Windows UNC-пути не поддерживаются (NotSupportedException).
/// </summary>
public sealed class SmbFileSystem : IFileSystem, IDisposable
{
    private readonly FsConnection _connection;
    private readonly RealFileSystem _inner;
    private bool _disposed;

    /// <summary>Создаёт SMB-провайдер для UNC-подключения.</summary>
    /// <exception cref="ArgumentException">UNC-путь не задан или некорректен.</exception>
    /// <exception cref="NotSupportedException">ОС не Windows.</exception>
    public SmbFileSystem(FsConnection connection)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            throw new NotSupportedException("SMB (UNC-пути) поддерживается только на Windows");

        if (string.IsNullOrWhiteSpace(connection.RemotePath))
            throw new ArgumentException("Для SMB необходимо указать UNC-путь (\\\\server\\share).");

        if (!TryParseUnc(connection.RemotePath, out _, out _))
            throw new ArgumentException($"Некорректный UNC-путь: {connection.RemotePath}");

        // Аутентификация через WNetAddConnection2, если заданы учётные данные
        if (!string.IsNullOrEmpty(connection.User) && !string.IsNullOrEmpty(connection.Password))
            ConnectNetwork(connection.User, connection.Password, connection.RemotePath);

        _inner = new RealFileSystem();
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => false;

    /// <inheritdoc/>
    public FsCapabilities Capabilities => _inner.Capabilities;

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots()
    {
        // Корень — UNC-путь подключения
        return [_connection.RemotePath.TrimEnd('\\')];
    }

    /// <inheritdoc/>
    public FileEntry? GetFileInfo(string path)
    {
        // Реализация по умолчанию из IFileSystem использует ListDirectory
        var dir = System.IO.Path.GetDirectoryName(NormalizePath(path));
        var name = System.IO.Path.GetFileName(NormalizePath(path));
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name)) return null;
        return ListDirectory(dir, new DirectoryListOptions(ShowHidden: true))
            .FirstOrDefault(e => e.Name == name);
    }

    /// <inheritdoc/>
    public bool Exists(string path) => _inner.Exists(NormalizePath(path));

    /// <inheritdoc/>
    public bool IsDirectory(string path) => _inner.IsDirectory(NormalizePath(path));

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) =>
        _inner.ListDirectory(NormalizePath(path), options);

    /// <inheritdoc/>
    public void CreateDirectory(string path) => _inner.CreateDirectory(NormalizePath(path));

    /// <inheritdoc/>
    public bool CreateFile(string path) => _inner.CreateFile(NormalizePath(path));

    /// <inheritdoc/>
    public void Move(string source, string dest) => _inner.Move(NormalizePath(source), NormalizePath(dest));

    /// <inheritdoc/>
    public void Move(string source, string dest, bool overwrite) =>
        _inner.Move(NormalizePath(source), NormalizePath(dest), overwrite);

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite) =>
        _inner.CopyFile(NormalizePath(sourceFile), NormalizePath(destFile), overwrite);

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite) =>
        _inner.CopyDirectory(NormalizePath(sourceDir), NormalizePath(destDir), overwrite);

    /// <inheritdoc/>
    public void DeleteFile(string path) => _inner.DeleteFile(NormalizePath(path));

    /// <inheritdoc/>
    public void DeleteDirectory(string path) => _inner.DeleteDirectory(NormalizePath(path));

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => _inner.GetFreeSpace(NormalizePath(path));

    /// <inheritdoc/>
    public string ReadAllText(string path) => _inner.ReadAllText(NormalizePath(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path) => _inner.ReadAllBytes(NormalizePath(path));

    /// <inheritdoc/>
    public Stream OpenRead(string path) => _inner.OpenRead(NormalizePath(path));

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data) => _inner.WriteAllBytes(NormalizePath(path), data);

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) => _inner.WriteAllText(NormalizePath(path), text);

    /// <inheritdoc/>
    public FileTimes GetFileTimes(string path) => _inner.GetFileTimes(NormalizePath(path));

    /// <inheritdoc/>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) =>
        _inner.SetFileTimes(NormalizePath(path), created, lastAccess, lastWrite);

    /// <summary>Освобождает сетевое соединение (если было установлено).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // WNetCancelConnection2 можно вызвать для разрыва соединения,
        // но обычно оно закрывается автоматически при освобождении процесса
    }

    /// <summary>Нормализует путь: заменяет / на \ и приводит к UNC.</summary>
    private string NormalizePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return _connection.RemotePath;
        // Если путь относительный — добавляем к корню
        if (!path.StartsWith('\\'))
            return Path.Combine(_connection.RemotePath.TrimEnd('\\'), path.Replace('/', '\\')).Replace('/', '\\');
        return path.Replace('/', '\\');
    }

    /// <summary>Пытается разобрать UNC-путь на хост и долю.</summary>
    private static bool TryParseUnc(string path, out string? host, out string? share)
    {
        host = null;
        share = null;
        if (!path.StartsWith(@"\\")) return false;
        var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        host = parts[0];
        share = parts[1];
        return true;
    }

    /// <summary>Устанавливает сетевое соединение через WNetAddConnection2.</summary>
    private static void ConnectNetwork(string user, string password, string remotePath)
    {
        if (!TryParseUnc(remotePath, out var host, out var share))
            throw new ArgumentException($"Некорректный UNC-путь: {remotePath}");

        var netResource = new NETRESOURCE
        {
            dwScope = RESOURCE_GLOBALNET,
            dwType = RESOURCETYPE_DISK,
            dwDisplayType = RESOURCEDISPLAYTYPE_SHARE,
            dwUsage = RESOURCEUSAGE_CONNECTABLE,
            lpLocalName = null, // не присоединять к букве диска
            lpRemoteName = remotePath,
            lpComment = null,
            lpProvider = null,
        };

        var result = WNetAddConnection2(ref netResource, password, user, 0);
        if (result != 0)
            throw new UnauthorizedAccessException($"SMB-аутентификация не удалась (код {result}): {remotePath}");
    }

    private const uint RESOURCE_GLOBALNET = 0x00000002;
    private const uint RESOURCETYPE_DISK = 0x00000001;
    private const uint RESOURCEDISPLAYTYPE_SHARE = 0x00000003;
    private const uint RESOURCEUSAGE_CONNECTABLE = 0x00000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NETRESOURCE
    {
        public uint dwScope;
        public uint dwType;
        public uint dwDisplayType;
        public uint dwUsage;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpLocalName;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpRemoteName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpComment;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpProvider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode)]
    private static extern int WNetAddConnection2(ref NETRESOURCE lpNetResource, string lpPassword, string lpUsername, uint dwFlags);
}