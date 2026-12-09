using Renci.SshNet;
using FiFM.Core.Remote;

namespace FiFM.Core;

/// <summary>
/// Реализация <see cref="IFileSystem"/> поверх SFTP (библиотека SSH.NET).
/// Пути трактуются как абсолютные пути SFTP-сервера (POSIX-стиль, корень «/»).
/// </summary>
public sealed class SftpFileSystem : IFileSystem, IDisposable
{
    private readonly SftpClient _client;
    private bool _disposed;

    /// <summary>Создаёт подключение и открывает SFTP-сессию.</summary>
    public SftpFileSystem(FsConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _client = new SftpClient(connection.Host, connection.EffectivePort, connection.User, connection.Password);

        // SEC-02: проверка подлинности сервера по отпечатку ключа хоста.
        // Если хранилище задано — сверяем отпечаток (TOFU по политике хранилища);
        // иначе принимаем ключ как прежде (обратная совместимость).
        _client.HostKeyReceived += (_, e) =>
        {
            if (connection.HostKeys is null)
            {
                e.CanTrust = true;
                return;
            }

            var fingerprint = FiFM.Core.Security.HostKeyFingerprint.FromKeyBytes(e.HostKey);
            var status = connection.HostKeys.VerifyOrTrust(connection.Host, connection.EffectivePort, fingerprint);
            switch (status)
            {
                case FiFM.Core.Security.HostKeyStatus.Match:
                    e.CanTrust = true;
                    break;
                case FiFM.Core.Security.HostKeyStatus.Mismatch:
                    // Ключ изменился — возможна MITM-атака: прерываем подключение
                    throw new FiFM.Core.Security.HostKeyNotTrustedException(
                        connection.Host, connection.EffectivePort, fingerprint);
                default:
                    // Неизвестный ключ без TOFU — просим подтверждения у пользователя
                    throw new FiFM.Core.Security.HostKeyNotTrustedException(
                        connection.Host, connection.EffectivePort, fingerprint);
            }
        };

        _client.Connect();

        if (!string.IsNullOrEmpty(connection.RemotePath) && connection.RemotePath != "/")
        {
            try { _client.ChangeDirectory(connection.RemotePath); }
            catch { /* каталог может отсутствовать — остаёмся в корне */ }
        }
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => true;

    /// <inheritdoc/>
    /// <remarks>
    /// Удалённая ФС по SFTP: POSIX-пути и Unix-права (атрибуты SSH.NET);
    /// ReliableTransport не объявляем — это сетевой транспорт.
    /// </remarks>
    public FsCapabilities Capabilities => FsCapabilities.Local(true).Without(FsCapabilityKind.ReliableTransport);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => ["/"];

    /// <inheritdoc/>
    public bool Exists(string path) => _client.Exists(path);

    /// <inheritdoc/>
    public bool IsDirectory(string path) => _client.Exists(path) && _client.Get(path).IsDirectory;

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var result = new List<FileEntry>();
        foreach (var item in _client.ListDirectory(path))
        {
            // Пропускаем служебные записи «.» и «..»
            if (item.Name is "." or "..") continue;

            var name = item.Name;
            if (!options.ShowHidden && name.StartsWith('.', StringComparison.Ordinal)) continue;
            if (options.FilterMask is { } mask && mask != "*" && !MaskMatcher.Matches(mask, name)) continue;

            result.Add(new FileEntry
            {
                FullPath = Combine(path, name),
                Name = name,
                IsDirectory = item.IsDirectory,
                Size = item.IsDirectory ? 0 : item.Length,
                Modified = item.LastWriteTime,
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
        _client.UploadFile(stream, path);
        return true;
    }

    /// <inheritdoc/>
    public void Move(string source, string dest) => _client.RenameFile(source, dest);

    /// <inheritdoc/>
    public bool SupportsUnixPermissions => true;

    /// <inheritdoc/>
    public int GetUnixMode(string path)
    {
        // Собираем режим rwx из булевых атрибутов SFTP
        var attrs = _client.Get(path).Attributes;
        int mode = 0;
        if (attrs.OwnerCanRead) mode |= 0b100000000;
        if (attrs.OwnerCanWrite) mode |= 0b010000000;
        if (attrs.OwnerCanExecute) mode |= 0b001000000;
        if (attrs.GroupCanRead) mode |= 0b000100000;
        if (attrs.GroupCanWrite) mode |= 0b000010000;
        if (attrs.GroupCanExecute) mode |= 0b000001000;
        if (attrs.OthersCanRead) mode |= 0b000000100;
        if (attrs.OthersCanWrite) mode |= 0b000000010;
        if (attrs.OthersCanExecute) mode |= 0b000000001;
        return mode;
    }

    /// <inheritdoc/>
    public void SetUnixMode(string path, int mode)
    {
        // SSH.NET: ChangePermissions(path, unix-режим в short)
        _client.ChangePermissions(path, (short)(mode & 0b111111111));
    }

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        if (!overwrite && Exists(destFile))
            throw new IOException($"Файл уже существует: {destFile}");

        using var memory = new MemoryStream();
        _client.DownloadFile(sourceFile, memory);
        memory.Position = 0;
        _client.UploadFile(memory, destFile);
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        _client.CreateDirectory(destDir);
        foreach (var item in _client.ListDirectory(sourceDir))
        {
            if (item.Name is "." or "..") continue;
            var src = Combine(sourceDir, item.Name);
            var dst = Combine(destDir, item.Name);
            if (item.IsDirectory)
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
        foreach (var item in _client.ListDirectory(path))
        {
            if (item.Name is "." or "..") continue;
            var full = Combine(path, item.Name);
            if (item.IsDirectory)
                DeleteDirectory(full);
            else
                _client.DeleteFile(full);
        }
        _client.DeleteDirectory(path);
    }

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => 0; // SFTP не предоставляет свободное место

    /// <inheritdoc/>
    public string ReadAllText(string path) =>
        System.Text.Encoding.UTF8.GetString(ReadAllBytes(path));

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path)
    {
        using var memory = new MemoryStream();
        _client.DownloadFile(path, memory);
        return memory.ToArray();
    }

    /// <inheritdoc/>
    /// <remarks>Настоящий потоковый канал SFTP без загрузки файла в память.</remarks>
    public Stream OpenRead(string path) => _client.OpenRead(path);

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        using var stream = new MemoryStream(data);
        _client.UploadFile(stream, path);
    }

    /// <inheritdoc/>
    /// <remarks>Настоящий потоковый канал SFTP: запись без буферизации файла в памяти.</remarks>
    public Stream OpenWrite(string path) => _client.Create(path);

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) =>
        WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text));

    /// <summary>Соединяет каталог и имя в путь SFTP.</summary>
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