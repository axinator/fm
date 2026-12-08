using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FiFM.Core;

/// <summary>Алгоритм контрольной суммы (этап 17, аналог TC Checksum).</summary>
public enum ChecksumAlgorithm
{
    /// <summary>MD5 (128 бит) — классика .md5-списков.</summary>
    Md5,

    /// <summary>SHA-1 (160 бит).</summary>
    Sha1,

    /// <summary>SHA-256 (256 бит).</summary>
    Sha256,
}

/// <summary>Результат вычисления одной контрольной суммы.</summary>
/// <param name="Path">Путь файла, для которого вычислена сумма.</param>
/// <param name="Algorithm">Алгоритм.</param>
/// <param name="HexHash">Хеш в нижнем регистре (шестнадцатеричный).</param>
public readonly record struct ChecksumResult(string Path, ChecksumAlgorithm Algorithm, string HexHash);

/// <summary>Результат проверки файла по контрольной сумме.</summary>
/// <param name="Path">Путь файла.</param>
/// <param name="Algorithm">Алгоритм.</param>
/// <param name="Expected">Ожидаемый хеш из списка.</param>
/// <param name="Actual">Фактический хеш файла.</param>
/// <param name="Status">Статус проверки.</param>
public readonly record struct ChecksumVerification(string Path, ChecksumAlgorithm Algorithm, string Expected, string Actual, ChecksumStatus Status);

/// <summary>Статус проверки контрольной суммы.</summary>
public enum ChecksumStatus
{
    /// <summary>Суммы совпадают.</summary>
    Ok,

    /// <summary>Суммы не совпадают (файл изменён).</summary>
    Mismatch,

    /// <summary>Файл отсутствует.</summary>
    Missing,

    /// <summary>Не удалось прочитать файл (ошибка доступа и т.п.).</summary>
    Error,
}

/// <summary>
/// Сервис контрольных сумм (этап 17): MD5/SHA1/SHA256 для файлов и
/// выделения, генерация и сравнение со списками в формате
/// «hash  имя» (md5sum/cksum), как в Total Commander (Ctrl+C контрольные суммы).
/// </summary>
public sealed class ChecksumService
{
    /// <summary>Размер буфера чтения файла.</summary>
    private const int BufferSize = 128 * 1024;

    /// <summary>Провайдер ФС, через который читаются файлы (VFS-01: без прямых System.IO).</summary>
    private readonly IFileSystem _fs;

    /// <summary>Создаёт сервис для указанной файловой системы (по умолчанию — локальная).</summary>
    public ChecksumService(IFileSystem? fileSystem = null)
    {
        _fs = fileSystem ?? new RealFileSystem();
    }

    /// <summary>Вычисляет контрольную сумму файла указанным алгоритмом.</summary>
    /// <exception cref="FileNotFoundException">Файл не найден.</exception>
    public string HashFile(string path, ChecksumAlgorithm algorithm)
    {
        if (!_fs.Exists(path))
            throw new FileNotFoundException($"Файл не найден: {path}", path);

        // Потоковое хеширование через IFileSystem.OpenRead: файл читается
        // буферами и не загружается в память целиком (подходит для больших файлов)
        using var hash = HashAlgorithm(algorithm);
        using var stream = _fs.OpenRead(path);
        var buffer = new byte[BufferSize];
        int read;
        while ((read = stream.Read(buffer)) > 0)
            hash.TransformBlock(buffer, 0, read, null, 0);
        hash.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(hash.Hash!).ToLowerInvariant();
    }

    /// <summary>Вычисляет контрольные суммы списка файлов (по одному алгоритму).</summary>
    public IReadOnlyList<ChecksumResult> HashFiles(IEnumerable<string> paths, ChecksumAlgorithm algorithm)
    {
        var results = new List<ChecksumResult>();
        foreach (var path in paths)
            results.Add(new ChecksumResult(path, algorithm, HashFile(path, algorithm)));
        return results;
    }

    /// <summary>
    /// Генерирует список контрольных сумм в формате md5sum:
    /// «&lt;хеш&gt;␣␣&lt;путь&gt;» — по одному файлу на строку.
    /// </summary>
    public string GenerateList(IEnumerable<string> paths, ChecksumAlgorithm algorithm)
    {
        var builder = new StringBuilder();
        foreach (var path in paths)
            builder.Append(HashFile(path, algorithm)).Append("  ").AppendLine(path);
        return builder.ToString();
    }

    /// <summary>Проверяет файл по ожидаемой сумме.</summary>
    public ChecksumVerification Verify(string path, ChecksumAlgorithm algorithm, string expectedHash)
    {
        try
        {
            var actual = HashFile(path, algorithm);
            var status = string.Equals(Normalize(expectedHash), actual, StringComparison.OrdinalIgnoreCase)
                ? ChecksumStatus.Ok
                : ChecksumStatus.Mismatch;
            return new ChecksumVerification(path, algorithm, Normalize(expectedHash), actual, status);
        }
        catch (FileNotFoundException)
        {
            return new ChecksumVerification(path, algorithm, Normalize(expectedHash), string.Empty, ChecksumStatus.Missing);
        }
        catch (Exception)
        {
            return new ChecksumVerification(path, algorithm, Normalize(expectedHash), string.Empty, ChecksumStatus.Error);
        }
    }

    /// <summary>
    /// Проверяет список «hash  путь» (формат md5sum/sha1sum).
    /// Строки без распознаваемого хеша пропускаются; относительные пути
    /// разрешаются от <paramref name="baseDir"/>.
    /// </summary>
    /// <returns>Список результатов проверки в порядке строк списка.</returns>
    public IReadOnlyList<ChecksumVerification> VerifyList(string listContent, ChecksumAlgorithm algorithm, string? baseDir = null)
    {
        var results = new List<ChecksumVerification>();
        foreach (var line in listContent.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var parsed = ParseLine(line);
            if (parsed is null) continue;
            var (hash, path) = parsed.Value;
            if (baseDir is not null && !Path.IsPathRooted(path))
                path = Path.Combine(baseDir, path);
            results.Add(Verify(path, algorithm, hash));
        }
        return results;
    }

    /// <summary>
    /// Разбирает строку списка «hash[пробелы]путь» (формат md5sum).
    /// Возвращает null, если строка пуста или хеш не распознан.
    /// </summary>
    public static (string Hash, string Path)? ParseLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;

        // Формат md5sum: «хеш» + два пробела (бинарный режим «*» или текстовый)
        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;

        var hash = parts[0];
        if (!IsHexHash(hash)) return null;

        // Путь может содержать пробелы — склеиваем остаток строки после хеша
        var index = line.IndexOf(hash, StringComparison.Ordinal);
        var path = line[(index + hash.Length)..].TrimStart(' ', '*');
        if (path.Length == 0) return null;
        return (hash.ToLowerInvariant(), path);
    }

    /// <summary>Проверяет, является ли строка шестнадцатеричным хешем (8–128 симв.).</summary>
    private static bool IsHexHash(string value)
    {
        if (value.Length is < 8 or > 128 || value.Length % 2 != 0) return false;
        foreach (var c in value)
            if (!char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f') and not (>= 'A' and <= 'F'))
                return false;
        return true;
    }

    /// <summary>Приводит хеш к нижнему регистру без пробелов.</summary>
    private static string Normalize(string hash) => hash.Trim().ToLowerInvariant();

    /// <summary>Создаёт экземпляр алгоритма хеширования.</summary>
    private static HashAlgorithm HashAlgorithm(ChecksumAlgorithm algorithm) => algorithm switch
    {
        ChecksumAlgorithm.Md5 => MD5.Create(),
        ChecksumAlgorithm.Sha1 => SHA1.Create(),
        ChecksumAlgorithm.Sha256 => SHA256.Create(),
        _ => throw new ArgumentOutOfRangeException(nameof(algorithm)),
    };
}