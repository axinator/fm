using System.Net;
using FluentFTP;
using FiFM.Core.Remote;

namespace FiFM.Core;

/// <summary>
/// Реализация <see cref="IFileSystem"/> поверх FTP/FTPS (библиотека FluentFTP).
/// Пути трактуются как абсолютные пути FTP-сервера (POSIX-стиль, корень «/»).
/// </summary>
public sealed class FtpFileSystem : IFileSystem, IDisposable
{
    private readonly FtpClient _client;
    private bool _disposed;

    /// <summary>Создаёт подключение и открывает FTP-сессию.</summary>
    public FtpFileSystem(FsConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _client = new FtpClient(connection.Host, connection.EffectivePort)
        {
            Credentials = new NetworkCredential(connection.User, connection.Password),
        };

        // FTPS — явный TLS; сертификат не проверяем (часто self-signed)
        if (connection.Protocol == FsProtocol.Ftps)
            _client.Config.EncryptionMode = FtpEncryptionMode.Explicit;
        _client.ValidateCertificate += (_, e) => e.Accept = true;

        _client.Connect();

        if (!string.IsNullOrEmpty(connection.RemotePath) && connection.RemotePath != "/")
        {
            try { _client.SetWorkingDirectory(connection.RemotePath); }
            catch { /* каталог может отсутствовать — остаёмся в корне */ }
        }
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => true;

    /// <inheritdoc/>
    /// <remarks>
    /// Удалённая ФС по FTP: POSIX-пути и Unix-права (SITE CHMOD/MLSD);
    /// ReliableTransport не объявляем — это сетевой транспорт.
    /// </remarks>
    public FsCapabilities Capabilities => FsCapabilities.Local(true).Without(FsCapabilityKind.ReliableTransport | FsCapabilityKind.Attributes);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => ["/"];

    /// <inheritdoc/>
    public bool Exists(string path) => _client.FileExists(path) || _client.DirectoryExists(path);

    /// <inheritdoc/>
    public bool IsDirectory(string path) => _client.DirectoryExists(path);

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var result = new List<FileEntry>();
        foreach (var item in _client.GetListing(path))
        {
            // Пропускаем служебные записи «.» и «..»
            if (item.Name is "." or "..") continue;

            var isDir = item.Type == FtpObjectType.Directory;
            var name = item.Name;

            if (!options.ShowHidden && name.StartsWith('.', StringComparison.Ordinal)) continue;
            if (options.FilterMask is { } mask && mask != "*" && !MaskMatcher.Matches(mask, name)) continue;

            result.Add(new FileEntry
            {
                FullPath = Combine(path, name),
                Name = name,
                IsDirectory = isDir,
                Size = isDir ? 0 : item.Size,
                Modified = item.Modified,
            });
        }

        return result
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <inheritdoc/>
    public void CreateDirectory(string path) => _client.CreateDirectory(path);

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        if (Exists(path)) return false;
        using var stream = new MemoryStream();
        _client.UploadStream(stream, path);
        return true;
    }

    /// <inheritdoc/>
    public void Move(string source, string dest) => _client.Rename(source, dest);

    /// <inheritdoc/>
    public bool SupportsUnixPermissions => true;

    /// <inheritdoc/>
    public int GetUnixMode(string path)
    {
        // FluentFTP: режим из MLSD/LIST (FtpListItem.Chmod); 644 по умолчанию
        var listing = _client.GetListing(path);
        if (listing.Length > 0) return listing[0].Chmod;
        var dir = System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "/";
        var name = System.IO.Path.GetFileName(path);
        var found = _client.GetListing(dir).FirstOrDefault(x => x.Name == name);
        return found?.Chmod ?? 0b110100100;
    }

    /// <inheritdoc/>
    public void SetUnixMode(string path, int mode)
    {
        // SITE CHMOD — стандартный способ смены прав на FTP-сервере
        var reply = _client.Execute("SITE CHMOD " + Convert.ToString(mode, 8));
        if (!reply.Success)
            throw new NotSupportedException(
                $"FTP-сервер не поддерживает смену прав: {reply.ErrorMessage ?? reply.Message}");
    }

    // ==================== Даты и время (META-01) ====================

    /// <inheritdoc/>
    /// <remarks>
    /// FTP знает только дату записи (MDTM); создание и доступ —
    /// MinValue (не поддерживаются протоколом).
    /// </remarks>
    public FileTimes GetFileTimes(string path)
    {
        // MDTM: если файла нет, сервер ответит ошибкой — FluentFTP бросит исключение
        var write = _client.GetModifiedTime(path);
        return new FileTimes(DateTime.MinValue, DateTime.MinValue, write);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// MFMT — установка только даты записи; остальные даты FTP
    /// не поддерживает и они игнорируются.
    /// </remarks>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        if (lastWrite is not { } w)
            throw new NotSupportedException("FTP поддерживает только дату записи");

        // MFMT может отсутствовать на старых серверах — проверяем ответ
        var reply = _client.Execute($"MFMT {w:yyyyMMddHHmmss} {path}");
        if (!reply.Success)
            throw new NotSupportedException(
                $"FTP-сервер не поддерживает смену даты: {reply.ErrorMessage ?? reply.Message}");
    }
    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        if (!overwrite && Exists(destFile))
            throw new IOException($"Файл уже существует: {destFile}");

        using var memory = new MemoryStream();
        _client.DownloadStream(memory, sourceFile);
        memory.Position = 0;
        _client.UploadStream(memory, destFile);
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        _client.CreateDirectory(destDir);
        foreach (var item in _client.GetListing(sourceDir))
        {
            if (item.Name is "." or "..") continue;
            var src = Combine(sourceDir, item.Name);
            var dst = Combine(destDir, item.Name);
            if (item.Type == FtpObjectType.Directory)
                CopyDirectory(src, dst, overwrite);
            else
                CopyFile(src, dst, overwrite);
        }
    }

    /// <inheritdoc/>
    public void DeleteFile(string path) => _client.DeleteFile(path);

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        // Рекурсивно удаляем содержимое, затем сам каталог
        foreach (var item in _client.GetListing(path))
        {
            if (item.Name is "." or "..") continue;
            var full = Combine(path, item.Name);
            if (item.Type == FtpObjectType.Directory)
                DeleteDirectory(full);
            else
                _client.DeleteFile(full);
        }
        _client.DeleteDirectory(path);
    }

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => 0; // FTP не предоставляет свободное место

    /// <inheritdoc/>
    public string ReadAllText(string path) =>
        System.Text.Encoding.UTF8.GetString(ReadAllBytes(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path)
    {
        using var memory = new MemoryStream();
        _client.DownloadStream(memory, path);
        return memory.ToArray();
    }

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        using var stream = new MemoryStream(data);
        _client.UploadStream(stream, path);
    }

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) =>
        WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Соединяет каталог и имя в путь FTP.</summary>
    private static string Combine(string dir, string name) =>
        dir.EndsWith('/', StringComparison.Ordinal) ? dir + name : dir + "/" + name;

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_client.IsConnected) _client.Disconnect();
        }
        catch
        {
            // Игнорируем ошибки при закрытии
        }
        _client.Dispose();
    }
}