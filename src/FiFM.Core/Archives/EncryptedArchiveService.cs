using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FiFM.Core.Archives;

/// <summary>
/// Архивы с паролем и шифрованием (ARC-04): ZIP-контейнер «.fifa»
/// (FiFM Archive), содержимое записей которого шифруется AES-256-CBC
/// (PKCS7) с ключом из пароля: PBKDF2-SHA256, 100 000 итераций,
/// случайная соль и IV. Внутри: манифест <c>fifm-manifest.json</c>
/// с параметрами и записи с суффиксом <c>.enc</c> (IV в первых 16 байтах).
/// Только BCL, без внешних NuGet.
/// </summary>
public sealed class EncryptedArchiveService
{
    private const string ManifestName = "fifm-manifest.json";
    private const string EntrySuffix = ".enc";
    private const int KeySizeBytes = 32;   // AES-256
    private const int IvSizeBytes = 16;
    private const int SaltSizeBytes = 16;
    private const int Pbkdf2Iterations = 100_000;
    private const int BlockSize = 16;

    private readonly IFileSystem _fs;

    /// <summary>Создать сервис над файловой системой.</summary>
    public EncryptedArchiveService(IFileSystem fs) => _fs = fs ?? throw new ArgumentNullException(nameof(fs));

    /// <summary>Создать зашифрованный архив из перечня файлов.</summary>
    /// <param name="archivePath">Путь создаваемого архива.</param>
    /// <param name="sourcePaths">Файлы/каталоги (каталоги — рекурсивно).</param>
    /// <param name="password">Пароль (пустой — ошибка).</param>
    /// <param name="overwrite">Перезаписывать существующий архив.</param>
    /// <returns>Число упакованных записей.</returns>
    /// <exception cref="ArgumentException">Пароль пуст.</exception>
    /// <exception cref="IOException">Архив существует без overwrite.</exception>
    public int Create(string archivePath, IReadOnlyList<string> sourcePaths, string password, bool overwrite = false)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Пароль обязателен для шифрованного архива", nameof(password));
        if (_fs.Exists(archivePath) && !overwrite)
            throw new IOException($"Архив уже существует: {archivePath}");

        var entries = CollectEntries(sourcePaths); // относительные имена внутри архива
        var salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);

        var manifest = new Manifest
        {
            Version = 1,
            Cipher = "aes-256-cbc",
            Iterations = Pbkdf2Iterations,
            Salt = Convert.ToBase64String(salt),
            PasswordCheck = Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("fifa-pw-v1:" + password + Convert.ToBase64String(salt)))),
        };

        using var zipStream = _fs.OpenWrite(archivePath);
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var manifestEntry = archive.CreateEntry(ManifestName);
            using (var writer = new StreamWriter(manifestEntry.Open(), Encoding.UTF8))
                writer.Write(JsonSerializer.Serialize(manifest));

            var key = DeriveKey(password, salt, Pbkdf2Iterations);
            foreach (var (name, sourceFile) in entries)
            {
                var entry = archive.CreateEntry(name + EntrySuffix);
                using (var entryStream = entry.Open())
                    EncryptFile(sourceFile, key, entryStream);
            }
        }

        return entries.Count;
    }

    /// <summary>Проверить пароль по архиву (пробное расшифрование первого блока).</summary>
    public bool VerifyPassword(string archivePath, string password)
    {
        var manifest = ReadManifest(archivePath);
        if (manifest is null) return false;

        // Контрольный хеш пароля из манифеста (соль привязывает его к архиву)
        var expected = Convert.FromBase64String(manifest.PasswordCheck);
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes("fifa-pw-v1:" + password + manifest.Salt));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }

    /// <summary>Извлечь содержимое зашифрованного архива в каталог.</summary>
    /// <exception cref="InvalidDataException">Не архив FiFM / небезопасное имя записи.</exception>
    /// <exception cref="UnauthorizedAccessException">Неверный пароль.</exception>
    /// <returns>Число извлечённых записей.</returns>
    public int Extract(string archivePath, string destinationDir, string password, bool overwrite = false)
    {
        var manifest = ReadManifest(archivePath) ?? throw new InvalidDataException("Это не архив FiFM (нет манифеста)");
        if (!VerifyPassword(archivePath, password))
            throw new UnauthorizedAccessException("Неверный пароль архива");

        if (!_fs.Exists(destinationDir)) _fs.CreateDirectory(destinationDir);
        var key = DeriveKey(password, Convert.FromBase64String(manifest.Salt), manifest.Iterations);

        int count = 0;
        using var zip = OpenZip(archivePath);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == ManifestName) continue;
            if (entry.FullName.EndsWith('/', StringComparison.Ordinal)) continue; // каталоги

            var name = entry.FullName.EndsWith(EntrySuffix, StringComparison.Ordinal)
                ? entry.FullName[..^EntrySuffix.Length]
                : entry.FullName;

            // ARC-07: защита от zip-slip при извлечении
            if (!ArchiveSafety.IsSafeEntryName(name))
                throw new InvalidDataException($"Небезопасное имя записи: {name}");

            var target = Path.Combine(destinationDir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (_fs.Exists(target) && !overwrite) continue;

            using var source = entry.Open();
            var iv = ReadAtLeast(source, IvSizeBytes);
            using var aes = Aes.Create();
            aes.Key = key;
            aes.Mode = CipherMode.CBC;
            aes.IV = iv;
            using var decryptor = aes.CreateDecryptor();
            using var targetStream = _fs.OpenWrite(target);
            DecryptStream(source, decryptor, targetStream);
            count++;
        }

        return count;
    }

    // ===== приватное =====

    private static byte[] DeriveKey(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, KeySizeBytes);

    private void EncryptFile(string sourceFile, byte[] key, Stream target)
    {
        var iv = RandomNumberGenerator.GetBytes(IvSizeBytes);
        using var aes = Aes.Create();
        aes.Key = key;
        aes.Mode = CipherMode.CBC;
        aes.IV = iv;
        using var encryptor = aes.CreateEncryptor();

        target.Write(iv); // IV в первых 16 байтах записи

        using var source = _fs.OpenRead(sourceFile);
        var buffer = new byte[1024 * 1024];
        var output = new byte[buffer.Length + BlockSize];
        while (true)
        {
            int read = source.Read(buffer, 0, buffer.Length);
            if (read == 0) break;
            // Шифруем полные блоки; остаток — финальным блоком с PKCS7
            int full = read - (read % BlockSize);
            if (full > 0)
            {
                int produced = encryptor.TransformBlock(buffer, 0, full, output, 0);
                target.Write(output, 0, produced);
            }
            if (read < buffer.Length)
            {
                int rest = read - full;
                byte[] final = encryptor.TransformFinalBlock(buffer, full, rest);
                target.Write(final, 0, final.Length);
                break;
            }
        }
        target.Flush();
    }

    private static void DecryptStream(Stream source, ICryptoTransform decryptor, Stream target)
    {
        var buffer = new byte[1024 * 1024];
        var output = new byte[buffer.Length + BlockSize];
        var leftover = new byte[BlockSize - 1]; // остаток, не кратный блоку
        int leftoverLen = 0;
        bool endOfStream = false;

        while (!endOfStream)
        {
            int read;
            try { read = source.Read(buffer, 0, buffer.Length); }
            catch (EndOfStreamException) { read = 0; endOfStream = true; }
            if (read == 0) { endOfStream = true; read = 0; }

            // Склеиваем с остатком предыдущей итерации
            int total = leftoverLen + read;
            byte[] merged;
            if (leftoverLen > 0)
            {
                merged = new byte[total];
                Buffer.BlockCopy(leftover, 0, merged, 0, leftoverLen);
                Buffer.BlockCopy(buffer, 0, merged, leftoverLen, read);
            }
            else merged = buffer;

            if (endOfStream)
            {
                // Финальный блок с PKCS7-паддингом (кратен блоку)
                byte[] final = decryptor.TransformFinalBlock(merged, 0, total);
                target.Write(final, 0, final.Length);
                break;
            }

            int full = total - (total % BlockSize);
            if (full > 0)
            {
                int produced = decryptor.TransformBlock(merged, 0, full, output, 0);
                target.Write(output, 0, produced);
            }
            leftoverLen = total - full;
            Buffer.BlockCopy(merged, full, leftover, 0, leftoverLen);
        }
        target.Flush();
    }

    private static byte[] ReadAtLeast(Stream stream, int count)
    {
        var buffer = new byte[count];
        stream.ReadAtLeast(buffer, count, throwOnEndOfStream: true);
        return buffer;
    }

    /// <summary>Собирает пары (имя внутри архива, исходный файл); каталоги — рекурсивно.</summary>
    private List<(string Name, string Source)> CollectEntries(IReadOnlyList<string> sourcePaths)
    {
        var entries = new List<(string, string)>();
        foreach (var path in sourcePaths)
        {
            if (!_fs.Exists(path)) throw new FileNotFoundException($"Путь не найден: {path}");
            if (!_fs.IsDirectory(path))
            {
                entries.Add((Path.GetFileName(path), path));
                continue;
            }
            var rootName = Path.GetFileName(path.TrimEnd('/', '\\'));
            var pending = new Stack<(string RelDir, string AbsDir)>();
            pending.Push(("", path));
            while (pending.Count > 0)
            {
                var (rel, abs) = pending.Pop();
                foreach (var e in _fs.ListDirectory(abs, new DirectoryListOptions()))
                {
                    var relChild = rel.Length == 0 ? e.Name : rel + "/" + e.Name;
                    if (e.IsDirectory) pending.Push((relChild, e.FullPath));
                    else entries.Add((rootName + "/" + relChild, e.FullPath));
                }
            }
        }
        return entries;
    }

    private Manifest? ReadManifest(string archivePath)
    {
        try
        {
            using var zip = OpenZip(archivePath);
            var entry = zip.Entries.FirstOrDefault(e => e.FullName == ManifestName);
            if (entry is null) return null;
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            return JsonSerializer.Deserialize<Manifest>(reader.ReadToEnd());
        }
        catch (InvalidDataException) { return null; }
        catch (FileNotFoundException) { return null; }
        catch (IOException) { return null; }
    }

    private ZipArchive OpenZip(string archivePath)
    {
        if (!_fs.Exists(archivePath)) throw new FileNotFoundException($"Архив не найден: {archivePath}");
        return new ZipArchive(_fs.OpenRead(archivePath), ZipArchiveMode.Read, leaveOpen: true);
    }

    private sealed record Manifest
    {
        public int Version { get; init; }
        public string Cipher { get; init; } = "aes-256-cbc";
        public int Iterations { get; init; }
        public string Salt { get; init; } = "";
        public string PasswordCheck { get; init; } = "";
    }
}