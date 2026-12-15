namespace FiFM.Core;

/// <summary>
/// Абстракция веток реестра Windows для регистрации команд контекстного
/// меню (OS-01). В тестах используется <see cref="FakeRegistry"/>.
/// </summary>
public interface IRegistryStore
{
    /// <summary>Создаёт ключ по полному пути и записывает параметр (строка).</summary>
    void SetStringValue(string keyPath, string valueName, string value);

    /// <summary>Создаёт ключ по полному пути (без параметров).</summary>
    void CreateKey(string keyPath);

    /// <summary>Удаляет ключ и всё дерево ниже.</summary>
    void DeleteKeyTree(string keyPath);

    /// <summary>Проверяет наличие ключа.</summary>
    bool KeyExists(string keyPath);
}

/// <summary>Результат регистрации/снятия интеграции: сколько ключей затронуто.</summary>
public sealed record ShellIntegrationResult(bool Succeeded, int KeysAffected, IReadOnlyList<string> Errors)
{
    public static ShellIntegrationResult Ok(int keys) => new(true, keys, []);
    public static ShellIntegrationResult Fail(IReadOnlyList<string> errors) => new(false, 0, errors);
}

/// <summary>
/// Интеграция с оболочкой Windows (OS-01): регистрация команд
/// «Открыть FiFM здесь» для каталогов и «Открыть FiFM» для файлов
/// в контекстном меню Проводника (ветка HKCU, без прав администратора).
/// </summary>
public sealed class WindowsShellIntegration
{
    /// <summary>Имя команды в реестре (ключи создаются ниже).</summary>
    public const string CommandId = "FiFM";

    private const string ShellRoot = @"HKCU\Software\Classes";
    private const string DirectoryKey = @"HKCU\Software\Classes\Directory\shell\FiFM";
    private const string DirectoryCommandKey = @"HKCU\Software\Classes\Directory\shell\FiFM\command";
    private const string BackgroundKey = @"HKCU\Software\Classes\Directory\background\shell\FiFM";
    private const string BackgroundCommandKey = @"HKCU\Software\Classes\Directory\background\shell\FiFM\command";
    private const string AppKey = @"HKCU\Software\Classes\Applications\FiFM.exe\shell\open\command";

    private readonly IRegistryStore _reg;
    private readonly string _exePath;

    public WindowsShellIntegration(IRegistryStore reg, string exePath)
    {
        ArgumentNullException.ThrowIfNull(reg);
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        _reg = reg;
        _exePath = exePath;
    }

    /// <summary>Командная строка для ключа command: «"путь\fiFM.exe" "%V"».</summary>
    public string CommandValue(string placeholder = "%V") => $"\"{_exePath}\" \"{placeholder}\"";

    /// <summary>Регистрирует команды контекстного меню. Возвращает число созданных ключей.</summary>
    public ShellIntegrationResult Register()
    {
        var keys = new[] { DirectoryKey, DirectoryCommandKey, BackgroundKey, BackgroundCommandKey, AppKey };
        try
        {
            foreach (var key in keys)
                _reg.CreateKey(key);

            _reg.SetStringValue(DirectoryKey, "", "Открыть FiFM здесь");
            _reg.SetStringValue(DirectoryCommandKey, "", CommandValue("%V"));
            _reg.SetStringValue(BackgroundKey, "", "Открыть FiFM здесь");
            _reg.SetStringValue(BackgroundCommandKey, "", CommandValue("%V"));
            _reg.SetStringValue(AppKey, "", CommandValue("%1"));
            return ShellIntegrationResult.Ok(keys.Length);
        }
        catch (Exception ex)
        {
            return ShellIntegrationResult.Fail([ex.Message]);
        }
    }

    /// <summary>Снимает регистрацию (удаляет ключи контекстного меню и приложения).</summary>
    public ShellIntegrationResult Unregister()
    {
        var keys = new[] { DirectoryCommandKey, DirectoryKey, BackgroundCommandKey, BackgroundKey, AppKey };
        try
        {
            foreach (var key in keys)
                if (_reg.KeyExists(key))
                    _reg.DeleteKeyTree(key);
            return ShellIntegrationResult.Ok(keys.Length);
        }
        catch (Exception ex)
        {
            return ShellIntegrationResult.Fail([ex.Message]);
        }
    }
}

/// <summary>
/// Хранилище реестра в памяти для тестов (OS-01): ключи — упорядоченный
/// набор строк, значения — словарь на каждый ключ.
/// </summary>
public sealed class FakeRegistry : IRegistryStore
{
    private readonly HashSet<string> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _values = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Все ключи (для проверок в тестах).</summary>
    public IReadOnlyCollection<string> Keys => _keys;

    /// <summary>Значения указанного ключа (пусто, если ключа нет).</summary>
    public IReadOnlyDictionary<string, string> ValuesOf(string keyPath) =>
        _values.GetValueOrDefault(keyPath) ?? new Dictionary<string, string>();

    /// <inheritdoc />
    public void CreateKey(string keyPath) => _keys.Add(Normalize(keyPath));

    /// <inheritdoc />
    public void SetStringValue(string keyPath, string valueName, string value)
    {
        var key = Normalize(keyPath);
        _keys.Add(key);
        if (!_values.TryGetValue(key, out var map))
            _values[key] = map = new Dictionary<string, string>(StringComparer.Ordinal);
        map[valueName] = value;
    }

    /// <inheritdoc />
    public void DeleteKeyTree(string keyPath)
    {
        var key = Normalize(keyPath);
        foreach (var k in _keys.Where(k => k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            _keys.Remove(k);
            _values.Remove(k);
        }
    }

    /// <inheritdoc />
    public bool KeyExists(string keyPath) => _keys.Contains(Normalize(keyPath));

    private static string Normalize(string path) => path.Trim('\\');
}
