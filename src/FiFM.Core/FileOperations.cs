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

    public FileOperations(IFileSystem fs) => _fs = fs;

    /// <summary>Создать каталог. Возвращает результат с описанием ошибки при неудаче.</summary>
    public OperationResult CreateDirectory(string path, string name)
    {
        var full = Path.Combine(path, name);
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
        var full = Path.Combine(path, name);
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
        var dir = Path.GetDirectoryName(path)!;
        var dest = Path.Combine(dir, newName);
        if (string.Equals(path, dest, StringComparison.Ordinal))
            return OperationResult.Ok(0); // имя не изменилось — no-op
        if (_fs.Exists(dest))
            return OperationResult.Fail(0, [$"«{newName}» уже существует"]);
        try
        {
            Directory.Move(path, dest);
            return OperationResult.Ok(1);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail(0, [ex.Message]);
        }
    }

    /// <summary>Удалить выбранные элементы (рекурсивно для каталогов).</summary>
    public OperationResult Delete(IReadOnlyList<FileEntry> items)
    {
        var errors = new List<string>();
        int done = 0;
        foreach (var item in items)
        {
            try
            {
                if (item.IsDirectory) _fs.DeleteDirectory(item.FullPath);
                else _fs.DeleteFile(item.FullPath);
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

    /// <summary>Общая реализация копирования/перемещения с прогрессом.</summary>
    private OperationResult Transfer(IReadOnlyList<FileEntry> items, string destDir,
        bool overwrite, bool move, Action<FileOperationProgress>? progress)
    {
        if (!Path.IsPathRooted(destDir) || !_fs.IsDirectory(destDir))
            return OperationResult.Fail(0, [$"Целевой каталог не найден: {destDir}"]);

        var errors = new List<string>();
        int done = 0;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            progress?.Invoke(new FileOperationProgress(i, items.Count, item.Name));
            var dest = Path.Combine(destDir, item.Name);

            // Защита от копирования элемента внутрь самого себя
            if (dest.StartsWith(item.FullPath + Path.DirectorySeparatorChar, StringComparison.Ordinal))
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
                    // Directory.Move работает и для файлов, и для каталогов;
                    // при неудаче (разные тома) — копирование с удалением источника
                    try
                    {
                        Directory.Move(item.FullPath, dest);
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

    /// <summary>Перемещение каталога: сначала пробуем rename, при неудаче — copy+delete.</summary>
    private void MoveDirectory(string source, string dest, bool overwrite)
    {
        try
        {
            Directory.Move(source, dest);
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
