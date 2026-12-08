namespace FiFM.Core;

/// <summary>Прогресс операции над файлами (для отображения в UI).</summary>
/// <param name="Processed">Сколько элементов обработано.</param>
/// <param name="Total">Всего элементов.</param>
/// <param name="CurrentName">Имя текущего обрабатываемого элемента.</param>
public readonly record struct FileOperationProgress(int Processed, int Total, string CurrentName)
{
    /// <summary>Доля выполнения 0..1.</summary>
    public double Fraction => Total == 0 ? 1 : Math.Clamp((double)Processed / Total, 0, 1);
}

/// <summary>Результат операции: успех, число выполненных действий и ошибки.</summary>
/// <param name="Succeeded">Операция завершилась без критических ошибок.</param>
/// <param name="ProcessedCount">Число успешно обработанных элементов.</param>
/// <param name="Errors">Описания ошибок по элементам.</param>
public sealed record OperationResult(bool Succeeded, int ProcessedCount, IReadOnlyList<string> Errors)
{
    /// <summary>Успешный результат без ошибок.</summary>
    public static OperationResult Ok(int count) => new(true, count, []);

    /// <summary>Неуспешный результат.</summary>
    public static OperationResult Fail(int count, IReadOnlyList<string> errors)
        => new(false, count, errors);
}

/// <summary>
/// Сервис файловых операций: копирование, перемещение, удаление,
/// переименование, создание файлов и каталогов.
/// Все операции работают через <see cref="IFileSystem"/> и
/// сообщают прогресс через <paramref name="progress"/>.
/// </summary>
public sealed class FileOperations
{
    private readonly IFileSystem _fs;
    private readonly Trash.TrashService? _trash;

    public FileOperations(IFileSystem fs, Trash.TrashService? trash = null)
    {
        _fs = fs;
        _trash = trash;
    }

    /// <summary>Создать каталог. Возвращает результат с описанием ошибки при неудаче.</summary>
    public OperationResult CreateDirectory(string path, string name)
    {
        // SEC-04: валидация имени перед созданием
        var nameCheck = PathValidator.ValidateName(name, _fs.SupportsPosixPaths);
        if (!nameCheck.IsValid) return OperationResult.Fail(0, [nameCheck.Error!]);
        var full = Combine(_fs, path, name);
        if (_fs.Exists(full))
            return OperationResult.Fail(0, [$"«{name}» уже существует"]);
        try
        {
            _fs.CreateDirectory(full);
            return OperationResult.Ok(1);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(0, [ex.Message]);
        }
    }

    /// <summary>Создать пустой файл.</summary>
    public OperationResult CreateFile(string path, string name)
    {
        // SEC-04: валидация имени перед созданием
        var nameCheck = PathValidator.ValidateName(name, _fs.SupportsPosixPaths);
        if (!nameCheck.IsValid) return OperationResult.Fail(0, [nameCheck.Error!]);
        var full = Combine(_fs, path, name);
        try
        {
            return _fs.CreateFile(full)
                ? OperationResult.Ok(1)
                : OperationResult.Fail(0, [$"Файл «{name}» уже существует"]);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(0, [ex.Message]);
        }
    }

    /// <summary>Переименовать файл или каталог в текущем каталоге.</summary>
    public OperationResult Rename(string path, string newName)
    {
        // SEC-04: валидация нового имени перед переименованием
        var nameCheck = PathValidator.ValidateName(newName, _fs.SupportsPosixPaths);
        if (!nameCheck.IsValid) return OperationResult.Fail(0, [nameCheck.Error!]);
        var dir = GetParentDir(path);
        var dest = Combine(_fs, dir, newName);
        if (string.Equals(path, dest, StringComparison.Ordinal))
            return OperationResult.Ok(0); // имя не изменилось — no-op
        if (_fs.Exists(dest))
            return OperationResult.Fail(0, [$"«{newName}» уже существует"]);
        try
        {
            _fs.Move(path, dest);
            return OperationResult.Ok(1);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(0, [ex.Message]);
        }
    }

    /// <summary>Удалить выбранные элементы (рекурсивно для каталогов).</summary>
    public OperationResult Delete(IReadOnlyList<FileEntry> items) => Delete(items, toTrash: false);

    /// <summary>
    /// Удалить выбранные элементы. При <paramref name="toTrash"/> и поддерживаемой
    /// корзине элементы переносятся в корзину (OPS-04, восстановление из ОС);
    /// иначе — безвозвратное рекурсивное удаление.
    /// </summary>
    public OperationResult Delete(IReadOnlyList<FileEntry> items, bool toTrash)
    {
        var errors = new List<string>();
        int done = 0;
        bool useTrash = toTrash && _trash is { IsSupported: true };
        foreach (var item in items)
        {
            try
            {
                if (useTrash)
                {
                    _trash!.SendToTrash(item.FullPath);
                }
                else if (item.IsDirectory)
                {
                    _fs.DeleteDirectory(item.FullPath);
                }
                else
                {
                    _fs.DeleteFile(item.FullPath);
                }
                done++;
            }
            catch (Exception ex)
            {
                errors.Add($"{item.Name}: {ex.Message}");
            }
        }
        return errors.Count == 0 ? OperationResult.Ok(done) : OperationResult.Fail(done, errors);
    }

    /// <summary>
    /// Копирование элементов из одного каталога в другой.
    /// Каталоги копируются рекурсивно; существующие файлы перезаписываются,
    /// если задано <paramref name="overwrite"/>.
    /// </summary>
    public OperationResult Copy(IReadOnlyList<FileEntry> items, string destDir,
        bool overwrite, Action<FileOperationProgress>? progress = null)
        => Transfer(items, destDir, overwrite, move: false, progress);

    /// <summary>
    /// Перемещение элементов. Внутри одного тома выполняется как быстрый rename;
    /// между томами — копирование с последующим удалением источника.
    /// </summary>
    public OperationResult Move(IReadOnlyList<FileEntry> items, string destDir,
        bool overwrite, Action<FileOperationProgress>? progress = null)
        => Transfer(items, destDir, overwrite, move: true, progress);

    /// <summary>
    /// Перенос между разными файловыми системами (локальная ↔ удалённая):
    /// копирование через <paramref name="destFs"/> с последующим удалением источника
    /// через <paramref name="sourceFs"/>. Возвращает результат с ошибками по элементам.
    /// </summary>
    public OperationResult TransferCross(IReadOnlyList<FileEntry> items, IFileSystem sourceFs,
        IFileSystem destFs, string destDir, bool overwrite, bool deleteSource,
        Action<FileOperationProgress>? progress = null,
        Action<OperationProgress>? byteProgress = null)
    {
        if (!destFs.IsDirectory(destDir))
            return OperationResult.Fail(0, [$"Целевой каталог не найден: {destDir}"]);

        var errors = new List<string>();
        int done = 0;
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            progress?.Invoke(new FileOperationProgress(i, items.Count, item.Name));
            var dest = Combine(destFs, destDir, item.Name);
            try
            {
                if (item.IsDirectory)
                {
                    // Каталог: рекурсивно перечитываем источник и пишем через destFs
                    if (!destFs.Exists(dest)) destFs.CreateDirectory(dest);
                    CopyCrossDirectory(sourceFs, destFs, item.FullPath, dest, overwrite, byteProgress);
                    if (deleteSource) sourceFs.DeleteDirectory(item.FullPath);
                }
                else
                {
                    // Файл: потоковое копирование через OpenRead/OpenWrite (VFS-03),
                    // без загрузки файла целиком в память и без временных файлов.
                    // (пути разных ФС несовместимы, поэтому без CopyFile)
                    if (!overwrite && destFs.Exists(dest))
                        throw new IOException($"Файл уже существует: {dest}");
                    CopyStream(sourceFs, item.FullPath, destFs, dest,
                        written => byteProgress?.Invoke(new OperationProgress(written, item.Size, item.Name)));
                    if (deleteSource) sourceFs.DeleteFile(item.FullPath);
                }
                done++;
            }
            catch (Exception ex)
            {
                errors.Add($"{item.Name}: {ex.Message}");
            }
        }
        progress?.Invoke(new FileOperationProgress(items.Count, items.Count, string.Empty));
        return errors.Count == 0 ? OperationResult.Ok(done) : OperationResult.Fail(done, errors);
    }

    /// <summary>Рекурсивное копирование каталога между разными файловыми системами.</summary>
    private void CopyCrossDirectory(IFileSystem sourceFs, IFileSystem destFs,
        string sourceDir, string destDir, bool overwrite, Action<OperationProgress>? byteProgress = null)
    {
        foreach (var entry in sourceFs.ListDirectory(sourceDir, new DirectoryListOptions(true)))
        {
            var dest = Combine(destFs, destDir, entry.Name);
            if (entry.IsDirectory)
            {
                if (!destFs.Exists(dest)) destFs.CreateDirectory(dest);
                CopyCrossDirectory(sourceFs, destFs, entry.FullPath, dest, overwrite, byteProgress);
            }
            else
            {
                if (!overwrite && destFs.Exists(dest)) continue;
                CopyStream(sourceFs, entry.FullPath, destFs, dest,
                    written => byteProgress?.Invoke(new OperationProgress(written, entry.Size, entry.Name)));
            }
        }
    }

    /// <summary>Размер буфера потокового копирования (VFS-03).</summary>
    private const int CopyBufferSize = 64 * 1024;

    /// <summary>
    /// Потоковое копирование файла между любыми IFileSystem (VFS-03):
    /// читает источник буферами и пишет в приёмник, без загрузки файла
    /// целиком в память и без временных файлов.
    /// <paramref name="onBytes"/> — опциональный отчёт о записанных байтах (OPS-08).
    /// </summary>
    internal static void CopyStream(IFileSystem sourceFs, string sourcePath,
        IFileSystem destFs, string destPath, Action<long>? onBytes = null)
    {
        using var source = sourceFs.OpenRead(sourcePath);
        using var dest = destFs.OpenWrite(destPath);
        var buffer = new byte[CopyBufferSize];
        long written = 0;
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            dest.Write(buffer, 0, read);
            written += read;
            onBytes?.Invoke(written);
        }
    }

    /// <summary>Общая реализация копирования/перемещения с прогрессом.</summary>
    private OperationResult Transfer(IReadOnlyList<FileEntry> items, string destDir,
        bool overwrite, bool move, Action<FileOperationProgress>? progress)
    {
        // У удалённых ФС (FTP/SFTP) пути posix-абсолютные, проверка через саму ФС
        var destOk = _fs.SupportsPosixPaths
            ? destDir.StartsWith('/', StringComparison.Ordinal)
            : Path.IsPathRooted(destDir);
        if (!destOk || !_fs.IsDirectory(destDir))
            return OperationResult.Fail(0, [$"Целевой каталог не найден: {destDir}"]);

        var errors = new List<string>();
        int done = 0;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            progress?.Invoke(new FileOperationProgress(i, items.Count, item.Name));
            var dest = Combine(_fs, destDir, item.Name);

            // Защита от копирования элемента внутрь самого себя
            if (dest.StartsWith(item.FullPath + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
                dest.StartsWith(item.FullPath + '/', StringComparison.Ordinal))
            {
                errors.Add($"{item.Name}: нельзя поместить в самого себя");
                continue;
            }

            try
            {
                if (item.IsDirectory)
                {
                    if (move) MoveDirectory(item.FullPath, dest, overwrite);
                    else _fs.CopyDirectory(item.FullPath, dest, overwrite);
                }
                else if (move)
                {
                    // Быстрый rename; при неудаче (разные тома) — копирование с удалением
                    try
                    {
                        _fs.Move(item.FullPath, dest);
                    }
                    catch (IOException)
                    {
                        _fs.CopyFile(item.FullPath, dest, overwrite);
                        _fs.DeleteFile(item.FullPath);
                    }
                }
                else
                {
                    // Копирование: источник остаётся нетронутым
                    _fs.CopyFile(item.FullPath, dest, overwrite);
                }
                done++;
            }
            catch (Exception ex)
            {
                errors.Add($"{item.Name}: {ex.Message}");
            }
        }

        progress?.Invoke(new FileOperationProgress(items.Count, items.Count, string.Empty));
        return errors.Count == 0 ? OperationResult.Ok(done) : OperationResult.Fail(done, errors);
    }

    /// <summary>Соединяет каталог и имя; для POSIX-ФС (FTP/SFTP) — через «/».</summary>
    private static string Combine(IFileSystem fs, string dir, string name)
        => fs.SupportsPosixPaths
            ? (dir.EndsWith('/', StringComparison.Ordinal) ? dir + name : dir + "/" + name)
            : Path.Combine(dir, name);

    /// <summary>Родительский каталог пути (POSIX-совместимо для удалённых ФС).</summary>
    private static string GetParentDir(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var idx = trimmed.LastIndexOfAny(['/', '\\']);
        if (idx <= 0) return "/";
        return trimmed[..idx];
    }

    /// <summary>Перемещение каталога: сначала пробуем rename, при неудаче — copy+delete.</summary>
    private void MoveDirectory(string source, string dest, bool overwrite)
    {
        try
        {
            _fs.Move(source, dest);
            return;
        }
        catch (IOException)
        {
            // Разные тома или частичное пересечение — переносим копии
        }
        _fs.CopyDirectory(source, dest, overwrite);
        _fs.DeleteDirectory(source);
    }
}
