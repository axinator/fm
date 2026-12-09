using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace FiFM.Core.Security;

/// <summary>
/// Хранилище секретов на Windows через DPAPI (SEC-01): каждый секрет
/// шифруется <c>CryptProtectData</c> в области текущей учётной записи
/// (<c>CRYPTPROTECT_UI_FORBIDDEN</c>), то есть расшифровать его может только
/// тот же пользователь ОС. Файлы лежат в каталоге конфигурации (<c>secrets/</c>);
/// отдельный индекс <c>index.json</c> хранит соответствия «ключ → имя файла»
/// (сами ключи не секретны, секреты — в зашифрованных блобах).
/// </summary>
public sealed class DpapiSecretStore : ISecretStore
{
    private const int CryptProtectUiForbidden = 0x1;

    private readonly string _dir;
    private readonly string _indexPath;
    private readonly object _gate = new();

    /// <summary>Каталог по умолчанию: <c>%APPDATA%/FiFM/secrets</c>.</summary>
    public DpapiSecretStore()
        : this(Path.Combine(JsonConfigStore.ConfigDirectory, "secrets")) { }

    /// <summary>Хранилище в указанном каталоге (используется в тестах).</summary>
    public DpapiSecretStore(string directory)
    {
        _dir = directory;
        _indexPath = Path.Combine(directory, "index.json");
    }

    /// <inheritdoc />
    public void Set(string key, string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(secret);
        lock (_gate)
        {
            Directory.CreateDirectory(_dir);
            var fileName = FileNameFor(key);
            File.WriteAllBytes(Path.Combine(_dir, fileName), Protect(secret));
            var index = LoadIndex();
            index[key] = fileName;
            SaveIndex(index);
        }
    }

    /// <inheritdoc />
    public bool TryGet(string key, out string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            var index = LoadIndex();
            if (!index.TryGetValue(key, out var fileName))
            {
                secret = string.Empty;
                return false;
            }
            var path = Path.Combine(_dir, fileName);
            if (!File.Exists(path))
            {
                secret = string.Empty;
                return false;
            }
            secret = Unprotect(File.ReadAllBytes(path));
            return true;
        }
    }

    /// <inheritdoc />
    public void Delete(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            var index = LoadIndex();
            if (index.Remove(key, out var fileName))
            {
                var path = Path.Combine(_dir, fileName);
                if (File.Exists(path)) File.Delete(path);
                SaveIndex(index);
            }
        }
    }

    /// <inheritdoc />
    public bool Contains(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        lock (_gate)
        {
            var index = LoadIndex();
            return index.ContainsKey(key)
                   && File.Exists(Path.Combine(_dir, index[key]));
        }
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> Keys
    {
        get { lock (_gate) return LoadIndex().Keys.ToList(); }
    }

    // ==================== внутреннее ====================

    /// <summary>Имя файла для ключа: SHA-256 от ключа (ключи не попадают на диск).</summary>
    private static string FileNameFor(string key)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash);
    }

    private Dictionary<string, string> LoadIndex()
    {
        if (!File.Exists(_indexPath)) return [];
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_indexPath)) ?? [];
        }
        catch (JsonException)
        {
            return []; // повреждённый индекс — стартуем с пустого
        }
    }

    private void SaveIndex(Dictionary<string, string> index) =>
        File.WriteAllText(_indexPath, JsonSerializer.Serialize(index));

    /// <summary>Шифрует строку DPAPI (область текущего пользователя).</summary>
    private static byte[] Protect(string text)
    {
        var input = DataBlob.FromBytes(Encoding.UTF8.GetBytes(text));
        var entropy = new DataBlob([]);
        var output = default(DataBlob);
        if (!CryptProtectData(ref input, null, ref entropy, IntPtr.Zero, IntPtr.Zero,
                CryptProtectUiForbidden, ref output))
            throw new System.IO.IOException($"DPAPI: не удалось зашифровать секрет (код {Marshal.GetLastWin32Error()}).");
        try
        {
            return output.ToArray();
        }
        finally
        {
            FreeBlob(ref input);
            FreeBlob(ref entropy);
            FreeBlob(ref output);
        }
    }

    /// <summary>Расшифровывает блок DPAPI.</summary>
    private static string Unprotect(byte[] blob)
    {
        var input = DataBlob.FromBytes(blob);
        var entropy = new DataBlob([]);
        var output = default(DataBlob);
        if (!CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero,
                CryptProtectUiForbidden, ref output))
            throw new System.IO.IOException($"DPAPI: не удалось расшифровать секрет (код {Marshal.GetLastWin32Error()}).");
        try
        {
            return Encoding.UTF8.GetString(output.ToArray());
        }
        finally
        {
            FreeBlob(ref input);
            FreeBlob(ref entropy);
            FreeBlob(ref output);
        }
    }

    private static void FreeBlob(ref DataBlob blob)
    {
        if (blob.pbData != IntPtr.Zero) LocalFree(blob.pbData);
        blob.pbData = IntPtr.Zero;
        blob.cbData = 0;
    }

    /// <summary>Управляемая обёртка над Win32 DATA_BLOB.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob(byte[] data)
    {
        public int cbData = data.Length;
        public IntPtr pbData = data.Length == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(data.Length);

        /// <summary>Создаёт блок и копирует байты в нативную память.</summary>
        public static DataBlob FromBytes(byte[] data)
        {
            var blob = new DataBlob(data);
            if (data.Length > 0) Marshal.Copy(data, 0, blob.pbData, data.Length);
            return blob;
        }

        public readonly byte[] ToArray()
        {
            if (pbData == IntPtr.Zero || cbData == 0) return [];
            var result = new byte[cbData];
            Marshal.Copy(pbData, result, 0, cbData);
            return result;
        }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr,
        ref DataBlob pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct,
        int dwFlags, ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct,
        int dwFlags, ref DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}

/// <summary>
/// Фабрика хранилища секретов (SEC-01): на Windows — DPAPI (секрет привязан
/// к учётной записи пользователя), на прочих ОС — хранилище в памяти
/// (секрет живёт до конца процесса, на диск не пишется).
/// </summary>
public static class SecretStoreFactory
{
    /// <summary>Создаёт хранилище, подходящее для текущей ОС.</summary>
    public static ISecretStore Create() =>
        OperatingSystem.IsWindows() ? new DpapiSecretStore() : new InMemorySecretStore();
}