namespace FiFM.Core.Trash;

/// <summary>
/// Сервис корзины (OPS-04): переносит файлы/каталоги в корзину ОС.
/// Для удалённых ФС и не поддерживаемых ОС используется обычный путь
/// вызывающего кода (удаление безвозвратно) — см. <see cref="IsSupported"/>.
/// </summary>
public sealed class TrashService
{
    private readonly ITrashBackend _backend;
    private readonly IFileSystem _fs;

    /// <summary>Создаёт сервис с явным бэкендом (для тестов) или авто-определением по ОС.</summary>
    public TrashService(IFileSystem fs, ITrashBackend? backend = null)
    {
        _fs = fs;
        _backend = backend ?? AutoDetect();
    }

    /// <summary>true — корзина поддерживается для текущей ОС.</summary>
    public bool IsSupported => _backend.IsSupported;

    /// <summary>Бэкенд (для отладки/тестов).</summary>
    public ITrashBackend Backend => _backend;

    /// <summary>Помещает путь в корзину; existence проверяется через IFileSystem.</summary>
    /// <exception cref="FileNotFoundException">Путь не найден.</exception>
    /// <exception cref="NotSupportedException">Корзина не поддерживается.</exception>
    public void SendToTrash(string path)
    {
        if (!_fs.Exists(path))
            throw new FileNotFoundException($"Путь не найден: {path}", path);
        _backend.SendToTrash(path);
    }

    private static ITrashBackend AutoDetect()
    {
        if (OperatingSystem.IsWindows()) return new WindowsTrashBackend();
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()) return new LinuxTrashBackend();
        return new UnsupportedTrashBackend();
    }
}

/// <summary>Бэкенд-заглушка для ОС без корзины: всегда бросает NotSupportedException.</summary>
public sealed class UnsupportedTrashBackend : ITrashBackend
{
    public bool IsSupported => false;
    public void SendToTrash(string path) =>
        throw new NotSupportedException("Корзина не поддерживается на этой платформе");
}