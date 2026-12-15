using System.IO;

namespace FiFM.Core;

/// <summary>
/// Точка монтирования: виртуальная папка → (источник, корневой путь).
/// </summary>
/// <param name="Alias">Имя виртуальной папки (уникальное, без '/' и '..').</param>
/// <param name="FileSystem">Целевая файловая система.</param>
/// <param name="Root">Корневой путь в целевой ФС (например, "/" или "E:\Docs").</param>
public sealed record MountPoint(string Alias, IFileSystem FileSystem, string Root);

/// <summary>
/// Виртуальная файловая система: объединяет несколько <see cref="IFileSystem"/> 
/// в единое дерево через алиасы-монтирования. Виртуальный корень «/» содержит 
/// папки с именами алиасов; каждая папка проксирует запросы к своему источнику.
/// </summary>
/// <remarks>
/// Пример: 
/// <code>
/// var vfs = new VirtualFolderFileSystem([
///     new("FTP", ftpFs, "/"),
///     new("S3", s3Fs, "/bucket"),
///     new("Local", localFs, "C:\\Projects")
/// ]);
/// // Виртуальные пути: /FTP/pub/file.txt, /S3/data.csv, /Local/src/main.cs
/// </code>
/// </remarks>
public sealed class VirtualFolderFileSystem : IFileSystem
{
    private readonly Dictionary<string, MountPoint> _mounts;
    private readonly string[] _aliases;

    /// <summary>Создаёт виртуальную ФС из списка точек монтирования.</summary>
    /// <exception cref="ArgumentException">Дублирующиеся алиасы или некорректные имена.</exception>
    public VirtualFolderFileSystem(IEnumerable<MountPoint> mounts)
    {
        _mounts = mounts.ToDictionary(m => m.Alias, StringComparer.OrdinalIgnoreCase);
        _aliases = _mounts.Keys.ToArray();

        // Валидация: алиасы не должны содержать '/' или быть '.'/'..'
        foreach (var alias in _aliases)
        {
            if (alias.Contains('/') || alias is "." or "..")
                throw new ArgumentException($"Некорректный алиас: {alias}");
        }
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => true; // Виртуальные пути всегда POSIX

    /// <inheritdoc/>
    public FsCapabilities Capabilities => new(
        FsCapabilityKind.PosixPaths |
        FsCapabilityKind.Move |
        FsCapabilityKind.CreateDirectory |
        FsCapabilityKind.CreateFile |
        FsCapabilityKind.DeleteFile |
        FsCapabilityKind.DeleteDirectory |
        FsCapabilityKind.CopyDirectory |
        FsCapabilityKind.Streaming |
        FsCapabilityKind.FileTimes |
        FsCapabilityKind.Attributes);

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => ["/"];

    /// <inheritdoc/>
    public bool Exists(string path)
    {
        var (mount, subPath) = Resolve(path);
        if (mount is null)
        {
            // Корень или прямой алиас
            var alias = ExtractAlias(path);
            return alias is not null && _mounts.ContainsKey(alias);
        }
        return mount.FileSystem.Exists(subPath);
    }

    /// <inheritdoc/>
    public bool IsDirectory(string path)
    {
        var (mount, subPath) = Resolve(path);
        if (mount is null)
        {
            var alias = ExtractAlias(path);
            return alias is not null && _mounts.ContainsKey(alias);
        }
        return mount.FileSystem.IsDirectory(subPath);
    }

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var (mount, subPath) = Resolve(path);
        if (mount is null)
        {
            // Листинг виртуального корня — папки-алиасы
            var result = new List<FileEntry>();
            foreach (var alias in _aliases)
            {
                if (!AcceptAlias(alias, options)) continue;
                result.Add(new FileEntry
                {
                    FullPath = "/" + alias,
                    Name = alias,
                    IsDirectory = true,
                    Size = 0,
                    Modified = DateTime.UtcNow,
                });
            }
            return result.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.Ordinal).ToList();
        }

        return mount.FileSystem.ListDirectory(subPath, options);
    }

    /// <inheritdoc/>
    public void CreateDirectory(string path)
    {
        var (mount, subPath) = Resolve(path);
        if (mount is not null)
            mount.FileSystem.CreateDirectory(subPath);
        // Создание алиаса — ошибка (алиасы статичны)
    }

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        var (mount, subPath) = Resolve(path);
        return mount?.FileSystem.CreateFile(subPath) ?? false;
    }

    /// <inheritdoc/>
    public void Move(string source, string dest, bool overwrite)
    {
        var (srcMount, srcPath) = Resolve(source);
        var (dstMount, dstPath) = Resolve(dest);

        if (srcMount is null || dstMount is null)
            throw new InvalidOperationException("Перемещение между алиасами не поддерживается");

        if (!ReferenceEquals(srcMount.FileSystem, dstMount.FileSystem))
            throw new InvalidOperationException("Перемещение между разными источниками не поддерживается");

        srcMount.FileSystem.Move(srcPath, dstPath, overwrite);
    }

    /// <inheritdoc/>
    public void Move(string source, string dest) => Move(source, dest, false);

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        var (srcMount, srcPath) = Resolve(sourceFile);
        var (dstMount, dstPath) = Resolve(destFile);

        if (srcMount is null || dstMount is null)
            throw new InvalidOperationException("Копирование между алиасами не поддерживается");

        if (!ReferenceEquals(srcMount.FileSystem, dstMount.FileSystem))
            throw new InvalidOperationException("Копирование между разными источниками не поддерживается");

        srcMount.FileSystem.CopyFile(srcPath, dstPath, overwrite);
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        var (srcMount, srcPath) = Resolve(sourceDir);
        var (dstMount, dstPath) = Resolve(destDir);

        if (srcMount is null || dstMount is null)
            throw new InvalidOperationException("Копирование между алиасами не поддерживается");

        if (!ReferenceEquals(srcMount.FileSystem, dstMount.FileSystem))
            throw new InvalidOperationException("Копирование между разными источниками не поддерживается");

        srcMount.FileSystem.CopyDirectory(srcPath, dstPath, overwrite);
    }

    /// <inheritdoc/>
    public void DeleteFile(string path)
    {
        var (mount, subPath) = Resolve(path);
        mount?.FileSystem.DeleteFile(subPath);
    }

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        var (mount, subPath) = Resolve(path);
        mount?.FileSystem.DeleteDirectory(subPath);
    }

    /// <inheritdoc/>
    public long GetFreeSpace(string path)
    {
        var (mount, subPath) = Resolve(path);
        return mount?.FileSystem.GetFreeSpace(subPath) ?? 0;
    }

    /// <inheritdoc/>
    public string ReadAllText(string path)
    {
        var (mount, subPath) = Resolve(path);
        return mount?.FileSystem.ReadAllText(subPath) ?? throw new FileNotFoundException($"Файл не найден: {path}");
    }

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path)
    {
        var (mount, subPath) = Resolve(path);
        return mount?.FileSystem.ReadAllBytes(subPath) ?? throw new FileNotFoundException($"Файл не найден: {path}");
    }

    /// <inheritdoc/>
    public Stream OpenRead(string path)
    {
        var (mount, subPath) = Resolve(path);
        return mount?.FileSystem.OpenRead(subPath) ?? throw new FileNotFoundException($"Файл не найден: {path}");
    }

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data)
    {
        var (mount, subPath) = Resolve(path);
        mount?.FileSystem.WriteAllBytes(subPath, data);
    }

    /// <inheritdoc/>
    public void WriteAllText(string path, string text)
    {
        var (mount, subPath) = Resolve(path);
        mount?.FileSystem.WriteAllText(subPath, text);
    }

    /// <inheritdoc/>
    public FileTimes GetFileTimes(string path)
    {
        var (mount, subPath) = Resolve(path);
        return mount?.FileSystem.GetFileTimes(subPath) ?? throw new FileNotFoundException($"Файл не найден: {path}");
    }

    /// <inheritdoc/>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        var (mount, subPath) = Resolve(path);
        mount?.FileSystem.SetFileTimes(subPath, created, lastAccess, lastWrite);
    }

    /// <summary>Разрешает виртуальный путь в (монтирование, подпуть).</summary>
    /// <returns>(null, путь) для корня или алиаса; иначе (монтирование, подпуть в источнике).</returns>
    private (MountPoint? Mount, string SubPath) Resolve(string path)
    {
        if (string.IsNullOrEmpty(path) || path == "/")
            return (null, "/");

        var trimmed = path.TrimStart('/');
        var slashIndex = trimmed.IndexOf('/');
        
        if (slashIndex < 0)
        {
            // Это либо корень, либо алиас
            var alias = trimmed;
            return _mounts.TryGetValue(alias, out var mount) ? (mount, mount.Root) : (null, path);
        }

        var aliasName = trimmed[..slashIndex];
        var subPath = trimmed[(slashIndex + 1)..];

        if (!_mounts.TryGetValue(aliasName, out var m))
            return (null, path);

        // Соединяем корень монтирования с подпутём
        var root = m.Root.TrimEnd('/');
        var fullSub = string.IsNullOrEmpty(subPath) ? root : $"{root}/{subPath}";
        return (m, fullSub);
    }

    /// <summary>Извлекает алиас из пути (если это корневой уровень).</summary>
    private string? ExtractAlias(string path)
    {
        if (string.IsNullOrEmpty(path) || path == "/") return null;
        var trimmed = path.TrimStart('/');
        var slashIndex = trimmed.IndexOf('/');
        return slashIndex < 0 ? trimmed : trimmed[..slashIndex];
    }

    /// <summary>Проверяет, приемлем ли алиас для отображения (скрытые/маска).</summary>
    private static bool AcceptAlias(string alias, DirectoryListOptions options)
    {
        if (!options.ShowHidden && alias.StartsWith('.')) return false;
        if (options.FilterMask is not null && !MaskMatcher.Matches(options.FilterMask, alias)) return false;
        return true;
    }
}