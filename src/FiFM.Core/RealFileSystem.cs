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
    /// <remarks>
    /// OPS-10: после копирования сохраняются даты/время источника
    /// (запись и доступ), иначе синхронизация по времени считает файлы
    /// разные после каждого копирования.
    /// </remarks>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        File.Copy(sourceFile, destFile, overwrite);
        RestoreTimes(sourceFile, destFile);
    }

    /// <inheritdoc />
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        Directory.CreateDirectory(destDir);
        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var destFile = Path.Combine(destDir, Path.GetFileName(file));
            File.Copy(file, destFile, overwrite);
            RestoreTimes(file, destFile);
        }
        foreach (var dir in Directory.GetDirectories(sourceDir))
        {
            CopyDirectory(dir, Path.Combine(destDir, Path.GetFileName(dir)), overwrite);
        }
        // Даты каталога восстанавливаем после наполнения содержимым
        RestoreTimes(sourceDir, destDir);
    }

    /// <summary>
    /// OPS-10: переносит даты записи и доступа с источника на приёмник.
    /// На платформах без поддержки дат (редкие ФС) ошибка игнорируется —
    /// копирование уже успешно.
    /// </summary>
    private static void RestoreTimes(string source, string dest)
    {
        try
        {
            var times = File.GetLastWriteTimeUtc(source);
            File.SetLastWriteTimeUtc(dest, times);
            File.SetLastAccessTimeUtc(dest, File.GetLastAccessTimeUtc(source));
        }
        catch (Exception ex) when (ex is PlatformNotSupportedException or IOException or UnauthorizedAccessException)
        {
            // Платформа не поддерживает даты — не считаем копирование ошибкой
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

    // ==================== Даты и время (META-01) ====================

    /// <inheritdoc />
    /// <exception cref="FileNotFoundException">Путь не существует.</exception>
    /// <remarks>
    /// На Unix дата создания может не поддерживаться: тогда возвращаем
    /// <see cref="DateTime.MinValue"/>, а не бросаем исключение.
    /// </remarks>
    public FileTimes GetFileTimes(string path)
    {
        if (!Exists(path))
            throw new FileNotFoundException($"Элемент не найден: {path}", path);

        DateTime created;
        try
        {
            // Directory.GetCreationTimeUtc тоже поддерживает каталоги
            created = Directory.Exists(path)
                ? Directory.GetCreationTimeUtc(path)
                : File.GetCreationTimeUtc(path);
        }
        catch (PlatformNotSupportedException)
        {
            // Unix-файловые системы без даты создания (EXT3 и т.п.)
            created = DateTime.MinValue;
        }

        var access = Directory.Exists(path)
            ? Directory.GetLastAccessTimeUtc(path)
            : File.GetLastAccessTimeUtc(path);
        var write = Directory.Exists(path)
            ? Directory.GetLastWriteTimeUtc(path)
            : File.GetLastWriteTimeUtc(path);
        return new FileTimes(created, access, write);
    }

    /// <inheritdoc />
    /// <exception cref="FileNotFoundException">Путь не существует.</exception>
    /// <remarks>
    /// Значения null оставляются без изменения; порядок важен —
    /// дата доступа должна читаться до даты записи.
    /// </remarks>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite)
    {
        if (!Exists(path))
            throw new FileNotFoundException($"Элемент не найден: {path}", path);

        if (created is { } c)
        {
            try
            {
                if (Directory.Exists(path)) Directory.SetCreationTimeUtc(path, c);
                else File.SetCreationTimeUtc(path, c);
            }
            catch (PlatformNotSupportedException)
            {
                // Платформа не поддерживает дату создания — молча пропускаем
            }
        }

        if (lastAccess is { } a)
        {
            if (Directory.Exists(path)) Directory.SetLastAccessTimeUtc(path, a);
            else File.SetLastAccessTimeUtc(path, a);
        }

        if (lastWrite is { } w)
        {
            if (Directory.Exists(path)) Directory.SetLastWriteTimeUtc(path, w);
            else File.SetLastWriteTimeUtc(path, w);
        }
    }

    /// <inheritdoc />
    public FileAttributes GetAttributes(string path)
    {
        if (!Exists(path))
            throw new FileNotFoundException($"Элемент не найден: {path}", path);

        return File.GetAttributes(path); // File.* работает и для каталогов
    }

    /// <inheritdoc />
    public void SetAttributes(string path, FileAttributes attributes)
    {
        if (!Exists(path))
            throw new FileNotFoundException($"Элемент не найден: {path}", path);

        File.SetAttributes(path, attributes); // File.* работает и для каталогов
    }

    // ===================== Именованные потоки NTFS (META-03, ADS) =====================

    /// <summary>Поддерживаются ли именованные потоки на текущей платформе.</summary>
    public static bool AdtSupported => OperatingSystem.IsWindows();

    private static void EnsureAdtSupported(string path)
    {
        if (!AdtSupported)
            throw new PlatformNotSupportedException("Именованные потоки NTFS доступны только в Windows");
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Файл не найден: {path}", path);
        // Двоеточие диска Windows (C:) допустимо; проверяем часть после диска
        var part = path.Length >= 2 && path[1] == ':' ? path[2..] : path;
        if (part.Contains(':'))
            throw new ArgumentException($"Путь уже содержит именованный поток: {path}");
    }

    private static string StreamPath(string path, string stream)
    {
        ArgumentException.ThrowIfNullOrEmpty(stream);
        if (stream.Contains(':') || stream.Contains('*') || stream.Contains('?'))
            throw new ArgumentException($"Недопустимое имя потока: {stream}");
        return path + ":" + stream;
    }

    /// <summary>Существует ли именованный поток у файла.</summary>
    public bool AdtStreamExists(string path, string stream) =>
        AdtSupported && File.Exists(StreamPath(path, stream));

    /// <summary>Читает содержимое именованного потока (потоковый режим).</summary>
    public byte[] ReadAdtStream(string path, string stream)
    {
        EnsureAdtSupported(path);
        var full = StreamPath(path, stream);
        using var fs = File.Open(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Записывает (создаёт/перезаписывает) именованный поток.</summary>
    public void WriteAdtStream(string path, string stream, byte[] data)
    {
        EnsureAdtSupported(path);
        ArgumentNullException.ThrowIfNull(data);
        File.WriteAllBytes(StreamPath(path, stream), data);
    }

    /// <summary>Удаляет именованный поток.</summary>
    public bool DeleteAdtStream(string path, string stream)
    {
        EnsureAdtSupported(path);
        var full = StreamPath(path, stream);
        if (!File.Exists(full)) return false;
        File.Delete(full);
        return true;
    }

    /// <summary>
    /// Перечисляет именованные потоки файла через «dir /r» (Win32 FindFirstFile
    /// шаблон «файл:*» не поддерживает).
    /// </summary>
    public IReadOnlyList<string> ListAdtStreams(string path)
    {
        EnsureAdtSupported(path);
        var result = new List<string>();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "cmd.exe",
            // chcp 65001 — чтобы вывод был в UTF-8; «dir /r» показывает именованные потоки
            Arguments = "/c chcp 65001 >nul & dir /r \"" + path + "\"",
            RedirectStandardOutput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException("Не удалось запустить dir");
        var baseName = System.IO.Path.GetFileName(path);
        foreach (var raw in proc.StandardOutput.ReadToEnd().Split('\n'))
        {
            // Ищем токен вида «имя_файла:поток» среди слов строки
            foreach (var token in raw.Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries))
            {
                if (!token.StartsWith(baseName + ":", StringComparison.OrdinalIgnoreCase))
                    continue;
                var stream = token[(baseName.Length + 1)..];
                // Токен вида «имя:поток:$DATA» — отрезаем служебную часть
                var secondColon = stream.IndexOf(':');
                if (secondColon >= 0) stream = stream[..secondColon];
                // Служебные потоки NTFS пропускаем
                if (stream.StartsWith("$DATA", StringComparison.OrdinalIgnoreCase) ||
                    stream.StartsWith("$I30", StringComparison.OrdinalIgnoreCase) ||
                    stream.StartsWith("$IndexAllocation", StringComparison.OrdinalIgnoreCase))
                    continue;
                result.Add(stream);
            }
        }
        proc.WaitForExit();
        return result;
    }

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
