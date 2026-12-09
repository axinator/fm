using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FiFM.Core.Security;

/// <summary>Результат сверки отпечатка ключа хоста с хранилищем (SEC-02).</summary>
public enum HostKeyStatus
{
    /// <summary>Хост не встречался — ключ неизвестен.</summary>
    Unknown,
    /// <summary>Отпечаток совпадает с сохранённым — сервер подлинный.</summary>
    Match,
    /// <summary>Отпечаток не совпадает — возможна MITM-атака или смена ключа.</summary>
    Mismatch,
}

/// <summary>Запись хранилища известных ключей хостов (стиль known_hosts, SEC-02).</summary>
/// <param name="Host">Хост сервера.</param>
/// <param name="Port">Порт сервера.</param>
/// <param name="Fingerprint">Отпечаток ключа в формате «SHA256:&lt;base64&gt;».</param>
public sealed record KnownHost(string Host, int Port, string Fingerprint);

/// <summary>
/// Хранилище известных ключей хостов (SEC-02): отпечатки серверов, которым
/// пользователь доверил. Хранится в JSON через <see cref="IFileSystem"/>
/// (тестируемо на in-memory ФС). Потокобезопасно.
/// </summary>
public sealed class HostKeyStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly object _gate = new();
    private List<KnownHost>? _cache;

    /// <summary>
    /// Создаёт хранилище; <paramref name="trustOnFirstUse"/> — автоматически
    /// доверять незнакомым ключам при первом подключении (TOFU, как в SSH).
    /// </summary>
    public HostKeyStore(IFileSystem fs, string path, bool trustOnFirstUse = false)
    {
        ArgumentNullException.ThrowIfNull(fs);
        ArgumentNullException.ThrowIfNull(path);
        _fs = fs;
        _path = path;
        TrustOnFirstUse = trustOnFirstUse;
    }

    /// <summary>Доверять ли незнакомым ключам автоматически (TOFU).</summary>
    public bool TrustOnFirstUse { get; set; }

    /// <summary>Все сохранённые записи.</summary>
    public IReadOnlyList<KnownHost> Entries
    {
        get { lock (_gate) return Load().ToList(); }
    }

    /// <summary>
    /// Сверяет отпечаток с сохранённым: Match — совпадает, Mismatch — отличается,
    /// Unknown — хост не встречался.
    /// </summary>
    public HostKeyStatus Verify(string host, int port, string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(fingerprint);
        lock (_gate)
        {
            var entry = Load().FindIndex(e => e.Host == host && e.Port == port);
            return entry < 0
                ? HostKeyStatus.Unknown
                : _cache![entry].Fingerprint == fingerprint
                    ? HostKeyStatus.Match
                    : HostKeyStatus.Mismatch;
        }
    }

    /// <summary>
    /// Сверяет отпечаток с учётом политики TOFU: незнакомый ключ при
    /// <see cref="TrustOnFirstUse"/> автоматически доверяется и считается совпавшим.
    /// Возвращает исходный статус (<see cref="HostKeyStatus.Mismatch"/> — ключ изменился,
    /// доверие не подменяется).
    /// </summary>
    public HostKeyStatus VerifyOrTrust(string host, int port, string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(fingerprint);
        var status = Verify(host, port, fingerprint);
        if (status == HostKeyStatus.Unknown && TrustOnFirstUse)
        {
            Trust(host, port, fingerprint);
            return HostKeyStatus.Match;
        }
        return status;
    }

    /// <summary>Сохраняет (заменяет) отпечаток для хоста — пользователь доверил ключ.</summary>
    public void Trust(string host, int port, string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(fingerprint);
        lock (_gate)
        {
            var list = Load();
            list.RemoveAll(e => e.Host == host && e.Port == port);
            list.Add(new KnownHost(host, port, fingerprint));
            Save(list);
        }
    }

    /// <summary>Удаляет запись о хосте (при смене ключа пользователем).</summary>
    public void Remove(string host, int port)
    {
        ArgumentNullException.ThrowIfNull(host);
        lock (_gate)
        {
            var list = Load();
            if (list.RemoveAll(e => e.Host == host && e.Port == port) > 0) Save(list);
        }
    }

    // ==================== внутреннее ====================

    private List<KnownHost> Load()
    {
        if (_cache is not null) return _cache;
        if (!_fs.Exists(_path)) return _cache = [];
        try
        {
            var json = Encoding.UTF8.GetString(_fs.ReadAllBytes(_path));
            return _cache = JsonSerializer.Deserialize<List<KnownHost>>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return _cache = []; // повреждённый файл — стартуем с пустого
        }
    }

    private void Save(List<KnownHost> list)
    {
        _cache = list;
        var dir = DirectoryOf(_path);
        if (!string.IsNullOrEmpty(dir) && !_fs.Exists(dir)) _fs.CreateDirectory(dir);
        _fs.WriteAllBytes(_path, JsonSerializer.SerializeToUtf8Bytes(list, JsonOptions));
    }

    private static string DirectoryOf(string path)
    {
        var idx = path.LastIndexOfAny(['/', '\\']);
        return idx <= 0 ? string.Empty : path[..idx];
    }
}

/// <summary>
/// Отпечатки ключей хостов в каноническом формате «SHA256:&lt;base64&gt;» (SEC-02).
/// </summary>
public static class HostKeyFingerprint
{
    /// <summary>Отпечаток из «сырых» байт ключа (например, X509Certificate2.RawData).</summary>
    public static string FromKeyBytes(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return "SHA256:" + Convert.ToBase64String(SHA256.HashData(key));
    }
}

/// <summary>
/// Исключение: ключ хоста не подтверждён пользователем (SEC-02).
/// Содержит отпечаток для запроса подтверждения.
/// </summary>
public sealed class HostKeyNotTrustedException : Exception
{
    /// <summary>Хост сервера.</summary>
    public string Host { get; }

    /// <summary>Порт сервера.</summary>
    public int Port { get; }

    /// <summary>Отпечаток ключа сервера («SHA256:&lt;base64&gt;»).</summary>
    public string Fingerprint { get; }

    public HostKeyNotTrustedException(string host, int port, string fingerprint, Exception? inner = null)
        : base($"Ключ хоста {host}:{port} не подтверждён (отпечаток {fingerprint}).")
    {
        Host = host;
        Port = port;
        Fingerprint = fingerprint;
    }
}