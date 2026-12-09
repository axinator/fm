namespace FiFM.Core.Security;

/// <summary>
/// Хранилище секретов (SEC-01): пароли удалённых подключений и иные
/// чувствительные данные. Реализации обязаны быть потокобезопасными.
/// Ключ — стабильная строка (см. <see cref="SecretKey.For"/>), значение — секрет.
/// </summary>
public interface ISecretStore
{
    /// <summary>Сохранить (или заменить) секрет по ключу.</summary>
    void Set(string key, string secret);

    /// <summary>Пытается прочитать секрет; false — ключ отсутствует.</summary>
    bool TryGet(string key, out string secret);

    /// <summary>Удаляет секрет; отсутствие ключа не является ошибкой.</summary>
    void Delete(string key);

    /// <summary>Присутствует ли ключ в хранилище.</summary>
    bool Contains(string key);

    /// <summary>Все ключи хранилища (без значений).</summary>
    IReadOnlyCollection<string> Keys { get; }
}

/// <summary>
/// Формирует стабильный ключ секрет для подключения: протокол + хост + пользователь.
/// Один и тот же ключ для одинаковых параметров подключения.
/// </summary>
public static class SecretKey
{
    /// <summary>Ключ для подключения <paramref name="connection"/> (без учёта пароля).</summary>
    public static string For(Remote.FsConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return $"{connection.Protocol}:{connection.Host}:{connection.User}";
    }
}