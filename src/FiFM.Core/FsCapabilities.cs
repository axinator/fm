namespace FiFM.Core;

/// <summary>
/// Возможности провайдера файловой системы (VFS-02).
/// UI и сервисы проверяют поддержку операций по флагам capabilities
/// и деградируют функционально, вместо вызова NotSupportedException.
/// Флаги — описательные: отражают фактические возможности провайдера,
/// а не ожиданий вызывающего кода.
/// </summary>
[Flags]
public enum FsCapabilityKind
{
    /// <summary>Ничего не поддерживается (заглушка для тестов).</summary>
    None = 0,

    /// <summary>Пути трактуются как POSIX («/»-корень, без дисков Windows).</summary>
    PosixPaths = 1 << 0,

    /// <summary>Поддерживаются Unix-права (chmod, режимы rwx).</summary>
    UnixPermissions = 1 << 1,

    /// <summary>Есть перемещение/переименование внутри ФС (move, а не copy+delete).</summary>
    Move = 1 << 2,

    /// <summary>Есть создание каталогов (включая промежуточные).</summary>
    CreateDirectory = 1 << 3,

    /// <summary>Есть создание пустого файла.</summary>
    CreateFile = 1 << 4,

    /// <summary>Есть удаление файлов.</summary>
    DeleteFile = 1 << 5,

    /// <summary>Есть рекурсивное удаление каталогов.</summary>
    DeleteDirectory = 1 << 6,

    /// <summary>Есть запрос свободного места на томе.</summary>
    FreeSpace = 1 << 7,

    /// <summary>Есть копирование каталогов (рекурсивно, с перекрытием).</summary>
    CopyDirectory = 1 << 8,

    /// <summary>В ФС можно открывать архивы как папки (провайдер архива).</summary>
    Archives = 1 << 9,

    /// <summary>Есть потоковое чтение больших файлов (чанками, для просмотрщика).</summary>
    Streaming = 1 << 10,

    /// <summary>
    /// Операции выполняются быстро и надёжно: нет сетевых задержек.
    /// UI может показывать прогресс и включать оптимистичные сценарии.
    /// </summary>
    ReliableTransport = 1 << 11,

    /// <summary>
    /// Поддерживается чтение и запись дат/времени элемента
    /// (создание/доступ/запись) — META-01.
    /// </summary>
    FileTimes = 1 << 12,

    /// <summary>
    /// Поддерживается чтение и установка атрибутов элемента
    /// (только чтение, скрытый, системный и др.) — META-02.
    /// </summary>
    Attributes = 1 << 13,
}

/// <summary>
/// Неизменяемый набор возможностей провайдера файловой системы.
/// Создаётся из enum-флагов; содержит удобные свойства-алиасы для
/// ранее существовавших булевых возможностей (<c>SupportsPosixPaths</c>,
/// <c>SupportsUnixPermissions</c>).
/// </summary>
public readonly record struct FsCapabilities(FsCapabilityKind Kind)
{
    /// <summary>Проверка одиночной возможности.</summary>
    public bool Has(FsCapabilityKind kind) => Kind.HasFlag(kind);

    /// <summary>Проверка набора возможностей (все перечисленные должны присутствовать).</summary>
    public bool HasAll(FsCapabilityKind kinds) => (Kind & kinds) == kinds;

    /// <summary>Набор без указанной возможности (удаление флага).</summary>
    public FsCapabilities Without(FsCapabilityKind kind) => new(Kind & ~kind);

    /// <summary>true — поддержка POSIX-путей (алиас флага PosixPaths).</summary>
    public bool SupportsPosixPaths => Has(FsCapabilityKind.PosixPaths);

    /// <summary>true — поддержка Unix-прав (алиас флага UnixPermissions).</summary>
    public bool SupportsUnixPermissions => Has(FsCapabilityKind.UnixPermissions);

    /// <summary>true — поддержка дат/времени (алиас флага FileTimes).</summary>
    public bool SupportsFileTimes => Has(FsCapabilityKind.FileTimes);

    /// <summary>true — поддержка атрибутов элемента (алиас флага Attributes, META-02).</summary>
    public bool SupportsAttributes => Has(FsCapabilityKind.Attributes);

    /// <summary>
    /// Возможности по умолчанию для локальной файловой системы ОС:
    /// POSIX-пути на Unix, права — только на Unix, всё прочее поддерживается.
    /// </summary>
    public static FsCapabilities Local(bool posix) =>
        new(FsCapabilityKind.Move |
            FsCapabilityKind.CreateDirectory |
            FsCapabilityKind.CreateFile |
            FsCapabilityKind.DeleteFile |
            FsCapabilityKind.DeleteDirectory |
            FsCapabilityKind.FreeSpace |
            FsCapabilityKind.CopyDirectory |
            FsCapabilityKind.Streaming |
            FsCapabilityKind.ReliableTransport |
            FsCapabilityKind.FileTimes |
            FsCapabilityKind.Attributes |
            (posix ? FsCapabilityKind.PosixPaths | FsCapabilityKind.UnixPermissions : 0));
}