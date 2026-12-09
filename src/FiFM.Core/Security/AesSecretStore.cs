using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FiFM.Core.Security;

/// <summary>
/// Хранилище секретов в зашифрованном файле (SEC-01). Все пары ключ→секрет
/// хранятся одним JSON-словарём, зашифрованным AES-256-GCM; на диск пишется
/// «версия + nonce + шифртекст с тегом». Доступ к файлу — через <see cref="IFileSystem"/>,
/// поэтому хранилище работает и для удалённых провайдеров и тестируемо в памяти.
/// </summary>
/// <remarks>
/// Ключ шифрования передаётся конструктором. В приложении ключ должен приходить
/// из системного хранилища (DPAPI в Windows, keyring в Linux); в тестах — фиксированный.
/// </remarks>
public sealed class AesSecretStore : ISecretStore
{
    private const byte Version = 1;
    private const int NonceSize = 12;  // стандартный nonce для GCM
    private const int KeySize = 32;    // AES-256
    private const int TagSize = 16;    // тег аутентификации GCM

    private static readonly JsonSerializerOptions JsonOptions = new();

    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly byte[] _key;
    private readonly object _gate = new();

    /// <summary>
    /// Создаёт хранилище; <paramref name="key"/> — 32 байта ключа AES-256.
    /// </summary>
    public AesSecretStore(IFileSystem fs, string path, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != KeySize)
            throw new ArgumentException($"Ключ должен быть {KeySize} байт (AES-256).", nameof(key));

        _fs = fs;
        _path = path;
        _key = (byte[])key.Clone();
    }

    /// <inheritdoc />
    public void Set(string key, string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(secret);
        lock (_gate)
        {
            var data = Load();
            data[key] = secret;
            Save(data);
        }
    }

    /// <inheritdoc />
    public bool TryGet(string key, out string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            return Load().TryGetValue(key, out secret!);
        }
    }

    /// <inheritdoc />
    public void Delete(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            var data = Load();
            if (data.Remove(key)) Save(data);
        }
    }

    /// <inheritdoc />
    public bool Contains(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            return Load().ContainsKey(key);
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> Keys
    {
        get { lock (_gate) return Load().Keys.ToList(); }
    }

    // ==================== внутреннее ====================

    /// <summary>Читает и расшифровывает словарь; при отсутствии файла — пустой.</summary>
    private Dictionary<string, string> Load()
    {
        if (!_fs.Exists(_path)) return [];
        var blob = _fs.ReadAllBytes(_path);
        if (blob.Length < 1 + NonceSize + TagSize) return [];
        if (blob[0] != Version) return []; // несовместимый формат — игнорируем

        // Раскладка: [версия][nonce][шифртекст N][тег 16]; N = длина - заголовок - тег
        int cipherLen = blob.Length - 1 - NonceSize - TagSize;
        if (cipherLen < 0) return [];

        var nonce = new byte[NonceSize];
        Buffer.BlockCopy(blob, 1, nonce, 0, NonceSize);
        var cipher = new byte[cipherLen];
        Buffer.BlockCopy(blob, 1 + NonceSize, cipher, 0, cipherLen);
        var tag = new byte[TagSize];
        Buffer.BlockCopy(blob, 1 + NonceSize + cipherLen, tag, 0, TagSize);

        try
        {
            var plain = new byte[cipherLen];
            using var gcm = new AesGcm(_key, TagSize);
            gcm.Decrypt(nonce, cipher, tag, plain);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(plain, JsonOptions)
                   ?? [];
        }
        catch (CryptographicException)
        {
            // Не удалось расшифровать (другой ключ / повреждение) — считаем пустым
            return [];
        }
    }

    /// <summary>Шифрует и записывает словарь на диск (создавая каталог).</summary>
    private void Save(Dictionary<string, string> data)
    {
        var plain = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var cipher = new byte[plain.Length];
        var tag = new byte[TagSize];
        using (var gcm = new AesGcm(_key, TagSize))
        {
            gcm.Encrypt(nonce, plain, cipher, tag);
        }

        // Раскладка: [версия][nonce][шифртекст][тег]
        var blob = new byte[1 + NonceSize + cipher.Length + TagSize];
        blob[0] = Version;
        Buffer.BlockCopy(nonce, 0, blob, 1, NonceSize);
        Buffer.BlockCopy(cipher, 0, blob, 1 + NonceSize, cipher.Length);
        Buffer.BlockCopy(tag, 0, blob, 1 + NonceSize + cipher.Length, TagSize);

        var dir = DirectoryOf(_path);
        if (!string.IsNullOrEmpty(dir) && !_fs.Exists(dir)) _fs.CreateDirectory(dir);
        _fs.WriteAllBytes(_path, blob);
    }

    /// <summary>Каталог файла с учётом стиля путей ФС.</summary>
    private static string DirectoryOf(string path)
    {
        var idx = path.LastIndexOfAny(['/', '\\']);
        return idx <= 0 ? string.Empty : path[..idx];
    }
}