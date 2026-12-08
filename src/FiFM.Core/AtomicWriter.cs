namespace FiFM.Core;

/// <summary>
/// Атомарная запись файла (OPS-09): данные пишутся во временный файл в том же
/// каталоге, затем временный файл атомарно заменяет целевой. При сбое записи
/// целевой файл остаётся нетронутым, временный удаляется.
/// </summary>
public static class AtomicWriter
{
    /// <summary>
    /// Записывает файл атомарно. <paramref name="write"/> получает поток
    /// временного файла; исключение внутри отменяет запись целиком.
    /// </summary>
    /// <param name="fs">Целевая файловая система.</param>
    /// <param name="destPath">Целевой путь.</param>
    /// <param name="write">Действия записи (пишет в поток временного файла).</param>
    /// <param name="overwrite">true — заменять существующий целевой файл.</param>
    public static void Write(IFileSystem fs, string destPath, Action<Stream> write, bool overwrite)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(write);

        var dir = DirectoryOf(destPath, fs);
        var name = NameOf(destPath);
        // Временный файл в том же каталоге — rename внутри одного тома атомарен
        var temp = CombinePath(dir, name + ".tmp-" + Guid.NewGuid().ToString("N"));

        try
        {
            using (var stream = fs.OpenWrite(temp))
            {
                write(stream);
            }
            // Атомарная замена: существующий файл удаляется только если overwrite
            if (fs.Exists(destPath))
            {
                if (!overwrite)
                    throw new IOException($"Файл уже существует: {destPath}");
                fs.DeleteFile(destPath);
            }
            fs.Move(temp, destPath, overwrite: true);
        }
        catch
        {
            // Сбой: убираем временный файл, целевой не трогаем
            TryDelete(fs, temp);
            throw;
        }
    }

    /// <summary>Каталог пути (лексически, через ФС-agnostичные правила).</summary>
    private static string DirectoryOf(string path, IFileSystem fs)
    {
        var posix = fs.SupportsPosixPaths;
        var idx = path.LastIndexOfAny(posix ? ['/'] : new[] { '/', '\\' });
        return idx <= 0 ? (posix ? "/" : string.Empty) : path[..idx];
    }

    private static string NameOf(string path)
    {
        var idx = path.LastIndexOfAny(new[] { '/', '\\' });
        return idx < 0 ? path : path[(idx + 1)..];
    }

    private static string CombinePath(string dir, string name) =>
        string.IsNullOrEmpty(dir) ? name : dir.TrimEnd('/', '\\') + "/" + name;

    private static void TryDelete(IFileSystem fs, string path)
    {
        try
        {
            if (fs.Exists(path)) fs.DeleteFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Временный файл не удалось удалить — не маскируем основную ошибку
        }
    }
}