namespace FiFM.Core;

/// <summary>
/// Журналирующая обёртка над <see cref="IFileSystem"/> (OPS-05): логирует все мутации
/// в <see cref="OperationJournal"/> и предоставляет Undo для последних операций.
/// </summary>
/// <remarks>
/// Отмена поддерживается для:
/// <list type="bullet">
/// <item>создания файлов/каталогов — отмена удаляет созданный объект;</item>
/// <item>удаления файлов — содержимое запоминается, отмена восстанавливает;</item>
/// <item>переименования/перемещений — отмена выполняет обратный Move;</item>
/// <item>записи в существующий файл — старое содержимое не запоминается (дорого);</item>
/// </list>
/// Удаление каталогов и копирование не отменяются автоматически.
/// </remarks>
public sealed class JournalingFileSystem : IFileSystem
{
    private readonly IFileSystem _inner;
    private readonly OperationJournal _journal;

    /// <summary>Журнал, куда пишутся операции.</summary>
    public OperationJournal Journal => _journal;

    /// <summary>Создаёт обёртку с собственным журналом заданной глубины.</summary>
    public JournalingFileSystem(IFileSystem inner, int journalCapacity = 100)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _journal = new OperationJournal(journalCapacity);
    }

    /// <summary>Создаёт обёртку с внешним журналом (общим для нескольких ФС).</summary>
    public JournalingFileSystem(IFileSystem inner, OperationJournal journal)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _journal = journal ?? throw new ArgumentNullException(nameof(journal));
    }

    /// <inheritdoc/>
    public bool SupportsPosixPaths => _inner.SupportsPosixPaths;

    /// <inheritdoc/>
    public FsCapabilities Capabilities => _inner.Capabilities;

    /// <inheritdoc/>
    public IReadOnlyList<string> GetRoots() => _inner.GetRoots();

    /// <inheritdoc/>
    public bool Exists(string path) => _inner.Exists(path);

    /// <inheritdoc/>
    public bool IsDirectory(string path) => _inner.IsDirectory(path);

    /// <inheritdoc/>
    public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) =>
        _inner.ListDirectory(path, options);

    /// <inheritdoc/>
    public void CreateDirectory(string path)
    {
        _inner.CreateDirectory(path);
        _journal.Record($"Создан каталог: {path}",
            () => _inner.DeleteDirectory(path),
            "Удалить созданный каталог");
    }

    /// <inheritdoc/>
    public bool CreateFile(string path)
    {
        var created = _inner.CreateFile(path);
        if (created)
            _journal.Record($"Создан файл: {path}",
                () => _inner.DeleteFile(path),
                "Удалить созданный файл");
        return created;
    }

    /// <inheritdoc/>
    public void Move(string source, string dest, bool overwrite)
    {
        _inner.Move(source, dest, overwrite);
        _journal.Record($"Перемещено: {source} → {dest}",
            () => _inner.Move(dest, source, false),
            "Вернуть на прежнее место");
    }

    /// <inheritdoc/>
    public void Move(string source, string dest) => Move(source, dest, false);

    /// <inheritdoc/>
    public void CopyFile(string sourceFile, string destFile, bool overwrite)
    {
        _inner.CopyFile(sourceFile, destFile, overwrite);
        _journal.Record($"Скопирован файл: {sourceFile} → {destFile}",
            () => _inner.DeleteFile(destFile),
            "Удалить копию");
    }

    /// <inheritdoc/>
    public void CopyDirectory(string sourceDir, string destDir, bool overwrite)
    {
        _inner.CopyDirectory(sourceDir, destDir, overwrite);
        _journal.Record($"Скопирован каталог: {sourceDir} → {destDir}",
            () => _inner.DeleteDirectory(destDir),
            "Удалить копию каталога");
    }

    /// <inheritdoc/>
    public void DeleteFile(string path)
    {
        // Запоминаем содержимое для возможной отмены
        byte[]? content = null;
        if (_inner.Exists(path) && !_inner.IsDirectory(path))
        {
            try { content = _inner.ReadAllBytes(path); }
            catch { content = null; }
        }

        _inner.DeleteFile(path);
        var captured = content;
        _journal.Record($"Удалён файл: {path}",
            captured is not null ? () => _inner.WriteAllBytes(path, captured!) : null,
            captured is not null ? "Восстановить файл" : null);
    }

    /// <inheritdoc/>
    public void DeleteDirectory(string path)
    {
        // Удаление каталога не отменяется автоматически (содержимое велико/неизвестно)
        _inner.DeleteDirectory(path);
        _journal.Record($"Удалён каталог: {path}");
    }

    /// <inheritdoc/>
    public long GetFreeSpace(string path) => _inner.GetFreeSpace(path);

    /// <inheritdoc/>
    public string ReadAllText(string path) => _inner.ReadAllText(path);

    /// <inheritdoc/>
    public byte[] ReadAllBytes(string path) => _inner.ReadAllBytes(path);

    /// <inheritdoc/>
    public Stream OpenRead(string path) => _inner.OpenRead(path);

    /// <inheritdoc/>
    public void WriteAllBytes(string path, byte[] data) => _inner.WriteAllBytes(path, data);

    /// <inheritdoc/>
    public void WriteAllText(string path, string text) => _inner.WriteAllText(path, text);

    /// <inheritdoc/>
    public FileTimes GetFileTimes(string path) => _inner.GetFileTimes(path);

    /// <inheritdoc/>
    public void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) =>
        _inner.SetFileTimes(path, created, lastAccess, lastWrite);
}