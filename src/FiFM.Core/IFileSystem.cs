namespace FiFM.Core;

using System.IO;

/// <summary>
/// Абстракция файловой системы. Позволяет подменять реальную ФС
/// в тестах и изолировать ядро от конкретной платформы.
/// </summary>
public interface IFileSystem
{
    /// <summary>
    /// true — пути трактуются как POSIX-пути сервера (FTP/SFTP, корень «/»);
    /// false — как локальные пути ОС (Windows/Unix), с нормализацией GetFullPath.
    /// </summary>
    bool SupportsPosixPaths => false;

    /// <summary>
    /// Полный набор возможностей провайдера (VFS-02). Сервисы и UI должны
    /// проверять поддержку операций по этому набору, а не гадать по типу ФС.
    /// По умолчанию — минимальный локальный набор без POSIX и прав.
    /// </summary>
    FsCapabilities Capabilities => FsCapabilities.Local(SupportsPosixPaths);

    /// <summary>Список корней (дисков Windows / точек монтирования Linux).</summary>
    IReadOnlyList<string> GetRoots();

    /// <summary>
    /// Сведения об одном файле/каталоге (EDIT-02: снимок метаданных для
    /// обнаружения внешних изменений). Null, если путь не существует.
    /// Реализация по умолчанию — поиск в списке родительского каталога.
    /// </summary>
    FileEntry? GetFileInfo(string path)
    {
        var dir = Path.GetDirectoryName(path);
        var name = Path.GetFileName(path);
        if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(name)) return null;
        return ListDirectory(dir, new DirectoryListOptions(ShowHidden: true))
            .FirstOrDefault(e => e.Name == name);
    }

    /// <summary>Проверка существования пути.</summary>
    bool Exists(string path);

    /// <summary>Проверка, что путь — каталог.</summary>
    bool IsDirectory(string path);

    /// <summary>Чтение каталога (с учётом опций отображения).</summary>
    IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options);

    /// <summary>Создание каталога (включая промежуточные).</summary>
    void CreateDirectory(string path);

    /// <summary>Создание пустого файла; возвращает false, если файл уже существует.</summary>
    bool CreateFile(string path);

    /// <summary>Переименование / перемещение внутри одного тома.</summary>
    void Move(string source, string dest);

    /// <summary>
    /// Переименование с перезаписью приёмника (OPS-09: атомарная замена).
    /// По умолчанию — удалить приёмник и переместить; провайдеры с атомарным
    /// rename (локальная ФС) переопределяют.
    /// </summary>
    void Move(string source, string dest, bool overwrite)
    {
        if (overwrite && Exists(dest)) DeleteFile(dest);
        Move(source, dest);
    }

    /// <summary>Копирование файла (переопределяет существующий).</summary>
    void CopyFile(string sourceFile, string destFile, bool overwrite);

    /// <summary>Копирование каталога рекурсивно.</summary>
    void CopyDirectory(string sourceDir, string destDir, bool overwrite);

    /// <summary>Удаление файла.</summary>
    void DeleteFile(string path);

    /// <summary>Удаление каталога рекурсивно.</summary>
    void DeleteDirectory(string path);

    /// <summary>Свободное место на томе, содержащем путь (в байтах).</summary>
    long GetFreeSpace(string path);

    /// <summary>Чтение содержимого файла как текста.</summary>
    string ReadAllText(string path);

    /// <summary>Чтение содержимого файла целиком в байтах.</summary>
    byte[] ReadAllBytes(string path);

    /// <summary>
    /// Открывает поток чтения файла без загрузки его целиком в память
    /// (VFS-01/VFS-03: сервисы работают потоково, без временных файлов).
    /// Реализации с поддержкой отдают настоящий потоковый поток;
    /// по умолчанию — адаптер поверх <see cref="ReadAllBytes"/>
    /// (для провайдеров без потокового API).
    /// </summary>
    Stream OpenRead(string path)
    {
        if (!Exists(path)) throw new FileNotFoundException($"Файл не найден: {path}", path);
        return new MemoryStream(ReadAllBytes(path));
    }

    /// <summary>Запись байтов в файл (создаёт/перезаписывает).</summary>
    void WriteAllBytes(string path, byte[] data);

    /// <summary>
    /// Открывает поток записи файла без буферизации всего файла в памяти
    /// (VFS-03: потоковая передача без временных файлов).
    /// Реализации с потоковым API отдают настоящий поток;
    /// по умолчанию — адаптер, который буферизует данные и фиксирует их
    /// через <see cref="WriteAllBytes"/> при disposal.
    /// </summary>
    Stream OpenWrite(string path)
    {
        return new WriteBackStream(this, path);
    }
    /// <summary>Запись текста в файл (создаёт/перезаписывает).</summary>
    void WriteAllText(string path, string text);

    /// <summary>
    /// true — ФС поддерживает Unix-права (chmod): FTP/SFTP и in-memory.
    /// Локальная ФС Windows — false (права NTFS не моделируются).
    /// </summary>
    bool SupportsUnixPermissions => false;

    /// <summary>
    /// Читает режим прав Unix (число 0..511, например 0644).
    /// По умолчанию — не поддерживается.
    /// </summary>
    int GetUnixMode(string path) =>
        throw new NotSupportedException("ФС не поддерживает права Unix");

    /// <summary>
    /// Устанавливает режим прав Unix (chmod). По умолчанию — не поддерживается.
    /// </summary>
    void SetUnixMode(string path, int mode) =>
        throw new NotSupportedException("ФС не поддерживает права Unix");

    /// <summary>
    /// Читает даты/время элемента (META-01): создание, доступ, запись.
    /// По умолчанию — не поддерживается; провайдеры с поддержкой
    /// объявляют флаг <see cref="FsCapabilityKind.FileTimes"/>.
    /// </summary>
    FileTimes GetFileTimes(string path) =>
        throw new NotSupportedException("ФС не поддерживает даты и время");

    /// <summary>
    /// Устанавливает даты/время элемента. Параметр null означает
    /// «оставить текущее значение без изменений». По умолчанию —
    /// не поддерживается.
    /// </summary>
    void SetFileTimes(string path, DateTime? created, DateTime? lastAccess, DateTime? lastWrite) =>
        throw new NotSupportedException("ФС не поддерживает даты и время");

    /// <summary>
    /// Читает атрибуты элемента (META-02): только чтение, скрытый,
    /// системный и др. По умолчанию — не поддерживается; провайдеры
    /// с поддержкой объявляют флаг <see cref="FsCapabilityKind.Attributes"/>.
    /// </summary>
    FileAttributes GetAttributes(string path) =>
        throw new NotSupportedException("ФС не поддерживает атрибуты");

    /// <summary>
    /// Устанавливает атрибуты элемента (замена полного набора).
    /// По умолчанию — не поддерживается.
    /// </summary>
    void SetAttributes(string path, FileAttributes attributes) =>
        throw new NotSupportedException("ФС не поддерживает атрибуты");
}

/// <summary>Опции отображения содержимого каталога.</summary>
/// <param name="ShowHidden">Показывать скрытые элементы.</param>
/// <param name="FilterMask">Маска имени, например "*.txt"; null — все файлы.</param>
public readonly record struct DirectoryListOptions(bool ShowHidden = true, string? FilterMask = null);

/// <summary>
/// Адаптер потока записи по умолчанию (VFS-03): буферизует данные в памяти
/// и при disposal фиксирует их через <see cref="IFileSystem.WriteAllBytes"/>.
/// Используется провайдерами без настоящего потокового API записи.
/// </summary>
internal sealed class WriteBackStream : Stream
{
    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly MemoryStream _buffer = new();
    private bool _disposed;

    public WriteBackStream(IFileSystem fs, string path)
    {
        _fs = fs;
        _path = path;
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("Поток только для записи");

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => _buffer.Write(buffer, offset, count);

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            _fs.WriteAllBytes(_path, _buffer.ToArray());
            _buffer.Dispose();
        }
        base.Dispose(disposing);
    }
}
