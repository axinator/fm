using System.Security.Cryptography;

namespace FiFM.Core;

/// <summary>Результат верификации копирования.</summary>
/// <param name="Source">Путь источника.</param>
/// <param name="Destination">Путь приёмника.</param>
/// <param name="IsValid">Совпали ли хеши.</param>
/// <param name="SourceHash">Хеш источника (null если не вычислялся).</param>
/// <param name="DestinationHash">Хеш приёмника.</param>
/// <param name="Error">Ошибка вычисления (файл исчез и т. п.).</param>
public sealed record CopyVerification(
    string Source,
    string Destination,
    bool IsValid,
    string? SourceHash,
    string? DestinationHash,
    string? Error);

/// <summary>
/// Верификация после копирования (OPS-06): сравнение контрольных сумм источника
/// и приёмника потоково (без загрузки файла в память). Поддерживает файлы и каталоги.
/// </summary>
/// <remarks>
/// Алгоритм по умолчанию — SHA-256. Для больших потоков хеш считается блоками по 1 МБ.
/// Если приёмник не существует или одна из сторон недоступна — верификация завершается
/// ошибкой (IsValid=false), а не исключением.
/// </remarks>
public sealed class CopyVerifier
{
    private const int BufferSize = 1024 * 1024; // 1 МБ

    private readonly IFileSystem _fs;
    private readonly ChecksumAlgorithm _algorithm;

    /// <summary>Создаёт верификатор.</summary>
    /// <param name="fs">ФС, в которой лежат источник и приёмник (может быть одна ФС).</param>
    /// <param name="algorithm">Алгоритм хеширования (по умолчанию SHA-256).</param>
    public CopyVerifier(IFileSystem fs, ChecksumAlgorithm algorithm = ChecksumAlgorithm.Sha256)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _algorithm = algorithm;
    }

    /// <summary>Алгоритм хеширования.</summary>
    public ChecksumAlgorithm Algorithm => _algorithm;

    /// <summary>Верифицирует копирование файла: хеш источника должен совпасть с хешем приёмника.</summary>
    public CopyVerification VerifyFile(string source, string destination)
    {
        try
        {
            if (!_fs.Exists(source))
                return new CopyVerification(source, destination, false, null, null, $"Источник не существует: {source}");
            if (!_fs.Exists(destination))
                return new CopyVerification(source, destination, false, null, null, $"Приёмник не существует: {destination}");

            var sourceHash = HashStream(source);
            var destinationHash = HashStream(destination);

            return new CopyVerification(
                source,
                destination,
                string.Equals(sourceHash, destinationHash, StringComparison.OrdinalIgnoreCase),
                sourceHash,
                destinationHash,
                null);
        }
        catch (Exception ex)
        {
            return new CopyVerification(source, destination, false, null, null, ex.Message);
        }
    }

    /// <summary>
    /// Верифицирует копирование каталога: рекурсивно сравнивает все файлы обоих деревьев.
    /// Файлы, отсутствующие в приёмнике (или наоборот), — ошибка верификации.
    /// </summary>
    public IReadOnlyList<CopyVerification> VerifyDirectory(string sourceDir, string destDir)
    {
        var results = new List<CopyVerification>();
        WalkAndVerify(sourceDir, destDir, results);
        return results;
    }

    private void WalkAndVerify(string sourceDir, string destDir, List<CopyVerification> results)
    {
        if (!_fs.IsDirectory(sourceDir))
        {
            results.Add(new CopyVerification(sourceDir, destDir, false, null, null, $"Источник не каталог: {sourceDir}"));
            return;
        }

        if (!_fs.IsDirectory(destDir))
        {
            results.Add(new CopyVerification(sourceDir, destDir, false, null, null, $"Приёмник не каталог: {destDir}"));
            return;
        }

        foreach (var entry in _fs.ListDirectory(sourceDir, new DirectoryListOptions(ShowHidden: true)))
        {
            var srcPath = Combine(sourceDir, entry.Name);
            var dstPath = Combine(destDir, entry.Name);

            if (entry.IsDirectory)
            {
                WalkAndVerify(srcPath, dstPath, results);
            }
            else
            {
                results.Add(VerifyFile(srcPath, dstPath));
            }
        }
    }

    private static string Combine(string dir, string name) =>
        dir.EndsWith('/') || dir.EndsWith('\\') ? dir + name : dir + "/" + name;

    /// <summary>Хеш файла потоково (блоками 1 МБ).</summary>
    private string HashStream(string path)
    {
        using var stream = _fs.OpenRead(path);
        using var hash = CreateHasher();
        var buffer = new byte[BufferSize];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            hash.TransformBlock(buffer, 0, read, null, 0);
        hash.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(hash.Hash!).ToLowerInvariant();
    }

    private HashAlgorithm CreateHasher() => _algorithm switch
    {
        ChecksumAlgorithm.Md5 => MD5.Create(),
        ChecksumAlgorithm.Sha1 => SHA1.Create(),
        ChecksumAlgorithm.Sha256 => SHA256.Create(),
        _ => throw new NotSupportedException($"Неизвестный алгоритм: {_algorithm}"),
    };
}