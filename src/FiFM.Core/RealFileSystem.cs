using System.IO;

namespace FiFM.Core;

/// <summary>
/// Реальная реализация <see cref="IFileSystem"/> поверх System.IO.
/// Работает на Windows и Linux без платформозависимого кода.
/// </summary>
public sealed class RealFileSystem : IFileSystem
{
    /// <inheritdoc />
    /// <remarks>
    /// Локальная ФС ОС: POSIX-пути и Unix-права — только на Unix-платформе.
    /// </remarks>
    public FsCapabilities Capabilities => FsCapabilities.Local(
        !OperatingSystem.IsWindows());

    /// <inheritdoc />
    public IReadOnlyList<string> GetRoots()
    {
        // На Windows это диски C:\, D:\ и т.д.; на Linux — "/", /mnt/...
        return DriveInfo.GetDrives()
            .Select(d => d.RootDirectory.FullName)
            .ToList();
    }

    /// <inheritdoc />
    public bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    /// <inheritdoc />
    public bool IsDirectory(string path) => Directory.Exists(path);

    /// <inheritdoc />
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options)
    {
        var entries = new List<FileEntry>();
        var di = new DirectoryInfo(path);

        // Каталоги
        foreach (var dir in di.EnumerateDirectories())
        {
            if (!options.ShowHidden && IsHiddenOnPlatform(dir)) continue;
            if (options.FilterMask is not null &&
                !MatchesMask(dir.Name, options.FilterMask)) continue;

            entries.Add(new FileEntry
            {
                FullPath = dir.FullName,
                Name = dir.Name,
                IsDirectory = true,
                Modified = dir.LastWriteTime,
                Attributes = dir.Attributes,
            });
        }

        // Файлы
        foreach (var file in di.EnumerateFiles())
        {
            if (!options.ShowHidden && IsHiddenOnPlatform(file)) continue;
            if (options.FilterMask is not null &&
                !MatchesMask(file.Name, options.FilterMask)) continue;

            entries.Add(new FileEntry
            {
                FullPath = file.FullName,
                Name = file.Name,
                IsDirectory = false,
                Size = file.Length,
                Modified = file.LastWriteTime,
                Attributes = file.Attributes,
            });
        }

        // Сортировка: каталоги первыми, затем по имени (без учёта регистра)
        return entries
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <inheritdoc />
    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    /// <inheritdoc />
    public bool CreateFile(string path)
    {
        if (File.Exists(path)) return false;
        using (File.Create(path)) { /* создаём пустой файл */ }
        return true;
    }

    /// <inheritdoc />
    public void Move(string source, string dest) => File.Move(source, dest, overwrite: false);

    /// <inheritdoc />
    /// <remarks>Атомарная замена на уровне ОС (OPS-09).</remarks>
    public void Move(string source, string dest, bool overwrite) => File.Move(source, dest, overwrite);

    /// <inheritdoc />
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
        => File.Copy(sourceFile, destFile, overwrite);

    /// <inheritdoc />
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            File.Copy(file, Path.Combine(destDir, Path.GetFileName(file)), overwrite);
        }
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)), overwrite);
        }
    }

    /// <inheritdoc />
    public void DeleteFile(string path) => File.Delete(path);

    /// <inheritdoc />
    public void DeleteDirectory(string path)
    {
        // Снимаем атрибут «только чтение» — иначе удаление не всегда возможно
        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(path, recursive: true);
    }

    /// <inheritdoc />
    public long GetFreeSpace(string path)
    {
        var root = Path.GetPathRoot(path);
        return root is not null && Directory.Exists(root)
            ? new DriveInfo(root).AvailableFreeSpace
            : 0;
    }

    /// <inheritdoc />
    public string ReadAllText(string path) => File.ReadAllText(path);

    /// <inheritdoc />
    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    /// <inheritdoc />
    /// <remarks>Настоящий потоковый доступ: файл читается буферами без загрузки в память.</remarks>
    public Stream OpenRead(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"Файл не найден: {path}", path);
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    /// <inheritdoc />
    public void WriteAllBytes(string path, byte[] data) => File.WriteAllBytes(path, data);

    /// <inheritdoc />
    /// <remarks>Настоящий потоковый доступ: запись буферами без буферизации файла в памяти.</remarks>
    public Stream OpenWrite(string path) =>
        new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);

    /// <inheritdoc />
    public void WriteAllText(string path, string text) => File.WriteAllText(path, text);

    /// <summary>Скрытость каталога: атрибут Hidden (Windows) или имя с точки (Unix).</summary>
    private static bool IsHiddenOnPlatform(FileSystemInfo info)
        => (info.Attributes & FileAttributes.Hidden) != 0
           || (info.Name.StartsWith('.') && !OperatingSystem.IsWindows());

    /// <summary>Сопоставление имени с маской (*, ?).</summary>
    private static bool MatchesMask(string name, string mask)
    {
        // Маска без символов подстановки — точное сравнение
        if (!mask.Contains('*') && !mask.Contains('?'))
            return string.Equals(name, mask, StringComparison.OrdinalIgnoreCase);
        return System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(mask, name);
    }
}
