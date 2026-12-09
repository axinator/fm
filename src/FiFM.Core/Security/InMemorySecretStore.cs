using System.Collections.Concurrent;

namespace FiFM.Core.Security;

/// <summary>
/// Хранилище секретов в памяти (SEC-01): живёт до конца процесса.
/// Используется как реализация по умолчанию и в тестах; на диске ничего нет.
/// </summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _data = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public void Set(string key, string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(secret);
        _data[key] = secret;
    }

    /// <inheritdoc />
    public bool TryGet(string key, out string secret)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _data.TryGetValue(key, out secret!);
    }

    /// <inheritdoc />
    public void Delete(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _data.TryRemove(key, out _);
    }

    /// <inheritdoc />
    public bool Contains(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return _data.ContainsKey(key);
    }

    /// <inheritdoc />
    public IReadOnlyCollection<string> Keys => _data.Keys.ToList();
}