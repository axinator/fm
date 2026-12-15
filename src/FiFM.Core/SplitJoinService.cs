namespace FiFM.Core;

/// <summary>
/// Разрезание и склейка файлов (OPS-10): разбиение большого файла на части
/// фиксированного размера (как split в Unix / «разделить файл» у Total
/// Commander) и обратная склейка частей в исходный файл с контролем
/// целостности по хешу SHA-256.
/// </summary>
public sealed class SplitJoinService
{
    private readonly IFileSystem _fs;

    /// <summary>Размер части по умолчанию — 64 МБ (лимит FAT32 с запасом).</summary>
    public const long DefaultChunkSize = 64L * 1024 * 1024;

    private const int BufferSize = 1024 * 1024;

    /// <summary>Создать сервис над указанной файловой системой.</summary>
    public SplitJoinService(IFileSystem fs) => _fs = fs ?? throw new ArgumentNullException(nameof(fs));

    /// <summary>Разрезать файл на части фиксированного размера.</summary>
    /// <param name="sourcePath">Исходный файл.</param>
    /// <param name="destDirectory">Каталог для частей.</param>
    /// <param name="chunkSize">Размер части в байтах.</param>
    /// <param name="prefix">Префикс имён частей.</param>
    /// <param name="progress">Прогресс (обработано байт, всего байт, имя текущей части).</param>
    /// <returns>Результат с числом созданных частей и хешем исходного файла.</returns>
    /// <exception cref="FileNotFoundException">Исходный файл не найден.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Некорректный размер части.</exception>
    public SplitResult Split(string sourcePath, string destDirectory, long chunkSize = DefaultChunkSize,
        string prefix = "part", IProgress<TransferProgress>? progress = null)
    {
        if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize), "Размер части должен быть положительным");
        if (!_fs.Exists(sourcePath) || _fs.IsDirectory(sourcePath))
            throw new FileNotFoundException($"Файл не найден: {sourcePath}");

        var errors = new List<string>();
        int index = 0;
        long total = _fs.GetFileInfo(sourcePath)?.Size ?? 0;
        long done = 0;
        string sourceHash;

        try
        {
            sourceHash = ComputeHash(sourcePath);
            if (!_fs.Exists(destDirectory)) _fs.CreateDirectory(destDirectory);

            using var source = _fs.OpenRead(sourcePath);
            var chunk = new byte[BufferSize];

            while (true)
            {
                int read = ReadUpTo(source, chunk, 0, chunkSize);
                if (read == 0) break;

                var partName = $"{prefix}_{index:D3}";
                var partPath = FileOperations.Combine(_fs, destDirectory, partName);
                _fs.WriteAllBytes(partPath, chunk.AsSpan(0, read).ToArray());
                done += read;
                index++;
                progress?.Report(new TransferProgress(done, total, partName));

                if (read < chunkSize) break; // последняя часть — исходный файл закончился
            }
        }
        catch (Exception ex)
        {
            errors.Add($"Разрезание не удалось: {ex.Message}");
            return new SplitResult(false, index, errors, null);
        }

        if (index == 0) errors.Add("Файл пуст — части не созданы");
        return new SplitResult(errors.Count == 0, index, errors, sourceHash);
    }

    /// <summary>Склеить части обратно в файл.</summary>
    /// <param name="partPaths">Пути частей в правильном порядке.</param>
    /// <param name="destPath">Итоговый файл.</param>
    /// <param name="expectedHash">Ожидаемый хеш SHA-256 исходного файла; при несовпадении — ошибка.</param>
    /// <param name="overwrite">Перезаписывать существующий итоговый файл.</param>
    /// <param name="progress">Прогресс (обработано байт, всего байт, имя текущей части).</param>
    public OperationResult Join(IReadOnlyList<string> partPaths, string destPath,
        string? expectedHash = null, bool overwrite = false, IProgress<TransferProgress>? progress = null)
    {
        if (partPaths.Count == 0) return OperationResult.Fail(0, new[] { "Не заданы части для склейки" });

        var errors = new List<string>();
        long total = 0;
        foreach (var p in partPaths)
        {
            if (!_fs.Exists(p)) { errors.Add($"Часть не найдена: {p}"); continue; }
            total += _fs.GetFileInfo(p)?.Size ?? 0;
        }
        if (errors.Count > 0) return OperationResult.Fail(0, errors);

        if (_fs.Exists(destPath))
        {
            if (!overwrite) return OperationResult.Fail(0, new[] { $"Файл уже существует: {destPath}" });
            _fs.DeleteFile(destPath);
        }

        try
        {
            using var dest = _fs.OpenWrite(destPath);
            long done = 0;
            for (int i = 0; i < partPaths.Count; i++)
            {
                using var part = _fs.OpenRead(partPaths[i]);
                var buffer = new byte[BufferSize];
                int read;
                while ((read = part.Read(buffer, 0, buffer.Length)) > 0)
                {
                    dest.Write(buffer, 0, read);
                    done += read;
                    progress?.Report(new TransferProgress(done, total, Path.GetFileName(partPaths[i])));
                }
            }
        }
        catch (Exception ex)
        {
            errors.Add($"Склейка не удалась: {ex.Message}");
            return OperationResult.Fail(partPaths.Count, errors);
        }

        if (expectedHash is not null)
        {
            var actual = ComputeHash(destPath);
            if (!string.Equals(actual, expectedHash, StringComparison.OrdinalIgnoreCase))
                return OperationResult.Fail(partPaths.Count,
                    new[] { $"Хеш не совпадает: ожидаемый {expectedHash}, фактический {actual}" });
        }

        return OperationResult.Ok(partPaths.Count);
    }

    /// <summary>Хеш SHA-256 файла (в нижнем регистре hex; для проверки при склейке).</summary>
    public string ComputeHash(string path)
    {
        using var stream = _fs.OpenRead(path);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>Читает до <paramref name="count"/> байт; возвращает фактическое число прочитанных.</summary>
    private static int ReadUpTo(System.IO.Stream stream, byte[] buffer, int offset, long count)
    {
        int total = 0;
        int limit = (int)Math.Min(count, int.MaxValue);
        while (total < limit)
        {
            int read = stream.Read(buffer, offset + total, limit - total);
            if (read == 0) break;
            total += read;
        }
        return total;
    }
}

/// <summary>Прогресс передачи байтов (для Split/Join).</summary>
/// <param name="Processed">Обработано байт.</param>
/// <param name="Total">Всего байт.</param>
/// <param name="CurrentName">Имя текущей части.</param>
public readonly record struct TransferProgress(long Processed, long Total, string CurrentName);

/// <summary>Результат разрезания файла.</summary>
/// <param name="Succeeded">Успех.</param>
/// <param name="PartsCreated">Число созданных частей.</param>
/// <param name="Errors">Ошибки.</param>
/// <param name="SourceHash">Хеш SHA-256 исходного файла для проверки при склейке.</param>
public readonly record struct SplitResult(bool Succeeded, int PartsCreated, IReadOnlyList<string> Errors, string? SourceHash);