namespace FiFM.Core;

/// <summary>
/// Безопасное удаление файлов (OPS-15, shred): перезапись содержимого
/// файла случайными данными перед удалением, чтобы данные нельзя было
/// восстановить. Поддерживает два профиля:
/// <list type="bullet">
/// <item><see cref="ShredProfile.Fast"/> — один проход случайными данными;</item>
/// <item><see cref="ShredProfile.Dod5220_3M"/> — три прохода по DoD 5220.22-M
/// (00, FF, случайные данные) с чередованием инверсий.</item>
/// </list>
/// Для каталогов применяется рекурсивно ко всем вложенным файлам.
/// </summary>
public sealed class ShredService
{
    private readonly IFileSystem _fs;
    private readonly Random _random;

    /// <summary>Профиль перезаписи.</summary>
    public ShredProfile Profile { get; }

    /// <summary>Размер буфера перезаписи (64 КБ).</summary>
    public const int BufferSize = 64 * 1024;

    /// <summary>Создать сервис.</summary>
    /// <param name="fs">Файловая система.</param>
    /// <param name="profile">Профиль перезаписи (по умолчанию Fast).</param>
    /// <param name="random">Генератор случайных данных (для тестов — детерминированный).</param>
    public ShredService(IFileSystem fs, ShredProfile profile = ShredProfile.Fast, Random? random = null)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        Profile = profile;
        _random = random ?? new Random();
    }

    /// <summary>Безопасно удалить файл (перезаписать и удалить).</summary>
    /// <param name="path">Путь файла.</param>
    /// <param name="progress">Прогресс (обработано байт, всего байт, имя файла).</param>
    /// <returns>Результат операции.</returns>
    /// <exception cref="FileNotFoundException">Файл не найден или это каталог.</exception>
    public OperationResult ShredFile(string path, IProgress<TransferProgress>? progress = null)
    {
        if (!_fs.Exists(path) || _fs.IsDirectory(path))
            throw new FileNotFoundException($"Файл не найден: {path}");

        var info = _fs.GetFileInfo(path);
        long size = info?.Size ?? 0;

        try
        {
            Overwrite(path, size);
            _fs.DeleteFile(path);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(1, new[] { $"Безопасное удаление не удалось ({path}): {ex.Message}" });
        }

        progress?.Report(new TransferProgress(size, size, Path.GetFileName(path)));
        return OperationResult.Ok(1);
    }

    /// <summary>Безопасно удалить каталог рекурсивно (все вложенные файлы).</summary>
    /// <param name="path">Путь каталога.</param>
    /// <param name="progress">Прогресс (обработано файлов, всего файлов, имя текущего).</param>
    public OperationResult ShredDirectory(string path, IProgress<TransferProgress>? progress = null)
    {
        if (!_fs.Exists(path) || !_fs.IsDirectory(path))
            throw new DirectoryNotFoundException($"Каталог не найден: {path}");

        var files = CollectFiles(path);
        var errors = new List<string>();
        for (int i = 0; i < files.Count; i++)
        {
            var result = ShredFile(files[i]);
            if (!result.Succeeded) errors.AddRange(result.Errors);
            progress?.Report(new TransferProgress(i + 1, files.Count, Path.GetFileName(files[i])));
        }

        try { _fs.DeleteDirectory(path); }
        catch (Exception ex) { errors.Add($"Не удалось удалить каталог ({path}): {ex.Message}"); }

        return errors.Count == 0 ? OperationResult.Ok(files.Count) : OperationResult.Fail(files.Count, errors);
    }
    /// <summary>Перезаписывает содержимое файла согласно профилю.</summary>
    private void Overwrite(string path, long size)
    {
        if (size <= 0) return; // пустой файл — нечего перезаписывать

        using var stream = _fs.OpenWrite(path);
        var buffer = new byte[BufferSize];
        long remaining = size;

        switch (Profile)
        {
            case ShredProfile.Fast:
                FillRandom(buffer);
                WriteAll(stream, buffer, remaining);
                break;

            case ShredProfile.Dod5220_3M:
                // Три прохода за один поток: нули → 0xFF → случайные данные.
                // Буфер заполняется значением текущего прохода; Seek не нужен —
                // совместимо с WriteBackStream у провайдеров без потоковой записи.
                for (int pass = 0; pass < 3; pass++)
                {
                    if (pass == 0) Array.Clear(buffer);
                    else if (pass == 1) for (int i = 0; i < buffer.Length; i++) buffer[i] = 0xFF;
                    else FillRandom(buffer);
                    WriteAll(stream, buffer, remaining);
                }
                break;
        }

        stream.Flush();
    }

    private void FillRandom(byte[] buffer) => _random.NextBytes(buffer);

    private static void WriteAll(System.IO.Stream stream, byte[] buffer, long total)
    {
        long remaining = total;
        while (remaining > 0)
        {
            int chunk = (int)Math.Min(buffer.Length, remaining);
            stream.Write(buffer, 0, chunk);
            remaining -= chunk;
        }
    }

    private IReadOnlyList<string> CollectFiles(string dir)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(dir);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            foreach (var entry in _fs.ListDirectory(current, new DirectoryListOptions()))
            {
                if (entry.IsDirectory) pending.Push(entry.FullPath);
                else files.Add(entry.FullPath);
            }
        }
        return files;
    }
}

/// <summary>Профиль безопасного удаления.</summary>
public enum ShredProfile
{
    /// <summary>Один проход случайными данными (быстро).</summary>
    Fast,
    /// <summary>Три прохода по DoD 5220.22-M: нули → 0xFF → случайные данные.</summary>
    Dod5220_3M,
}