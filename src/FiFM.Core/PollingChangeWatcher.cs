namespace FiFM.Core;

/// <summary>Вид изменения файловой записи.</summary>
public enum ChangeKind
{
    /// <summary>Создан новый элемент.</summary>
    Created,
    /// <summary>Удалён элемент.</summary>
    Deleted,
    /// <summary>Изменилось содержимое или атрибуты.</summary>
    Modified,
    /// <summary>Переименован (перемещён) элемент.</summary>
    Renamed,
}

/// <summary>Данные события изменения файловой системы.</summary>
public sealed class FileSystemChangeEventArgs : EventArgs
{
    /// <summary>Вид изменения.</summary>
    public required ChangeKind Kind { get; init; }

    /// <summary>Полный путь затронутого элемента.</summary>
    public required string Path { get; init; }

    /// <summary>Для <see cref="ChangeKind.Renamed"/> — старый путь.</summary>
    public string? OldPath { get; init; }

    /// <summary>Признак каталога.</summary>
    public bool IsDirectory { get; init; }
}

/// <summary>
/// Наблюдатель за изменениями каталога на произвольной ФС (VFS-09).
/// Работает для всех провайдеров через опрос (polling) с диффом снимков:
/// для локальных путей это дешёво, для сетевых — не требует сторонних механизмов.
/// </summary>
/// <remarks>
/// Дифф по непосредственным детям отслеживаемого каталога: имя → (каталог?, размер, дата).
/// Удалённые+созданные с совпадающим размером и датой трактуются как переименование.
/// Таймер создаётся лениво; для тестов и ручного режима есть <see cref="Poll"/>.
/// </remarks>
public sealed class PollingChangeWatcher : IDisposable
{
    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly TimeSpan _interval;
    private readonly Dictionary<string, Snapshot> _last = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private System.Threading.Timer? _timer;
    private bool _initialized;

    private readonly record struct Snapshot(bool IsDirectory, long Size, DateTime Modified);

    /// <summary>Происходит при обнаружении изменений (вызывается из потока таймера).</summary>
    public event EventHandler<FileSystemChangeEventArgs>? Changed;

    /// <summary>Число обнаруженных изменений за всё время (для диагностики/тестов).</summary>
    public int ChangeCount { get; private set; }

    /// <summary>Создаёт наблюдатель.</summary>
    /// <param name="fs">Целевая ФС (любой провайдер).</param>
    /// <param name="path">Отслеживаемый каталог.</param>
    /// <param name="interval">Период опроса; по умолчанию 2 секунды.</param>
    public PollingChangeWatcher(IFileSystem fs, string path, TimeSpan? interval = null)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _interval = interval ?? TimeSpan.FromSeconds(2);
        if (!_fs.Exists(_path) || !_fs.IsDirectory(_path))
            throw new DirectoryNotFoundException($"Каталог не найден: {_path}");
    }

    /// <summary>Запускает фоновый опрос.</summary>
    public void Start()
    {
        lock (_gate)
        {
            _timer ??= new System.Threading.Timer(_ => SafePoll(), null, _interval, _interval);
        }
    }

    /// <summary>Останавливает фоновый опрос.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>Один цикл опроса: снимок, дифф, события. Потокобезопасен.</summary>
    public void Poll()
    {
        lock (_gate)
        {
            var current = TakeSnapshot();

            // Первый Poll — инициализация снимка без событий
            if (!_initialized)
            {
                _initialized = true;
                foreach (var (k, v) in current) _last[k] = v;
                return;
            }

            var changes = Diff(_last, current);
            _last.Clear();
            foreach (var (k, v) in current) _last[k] = v;

            foreach (var change in changes)
            {
                ChangeCount++;
                Changed?.Invoke(this, change);
            }
        }
    }

    private void SafePoll()
    {
        try { Poll(); }
        catch { /* наблюдатель не должен ронять приложение при сбоях сети */ }
    }

    private Dictionary<string, Snapshot> TakeSnapshot()
    {
        var result = new Dictionary<string, Snapshot>(StringComparer.Ordinal);
        foreach (var entry in _fs.ListDirectory(_path, new DirectoryListOptions(ShowHidden: true)))
        {
            long size = 0;
            if (!entry.IsDirectory)
            {
                try { size = entry.Size; }
                catch { size = 0; }
            }
            result[entry.Name] = new Snapshot(entry.IsDirectory, size, entry.Modified);
        }
        return result;
    }

    private static List<FileSystemChangeEventArgs> Diff(
        Dictionary<string, Snapshot> oldState,
        Dictionary<string, Snapshot> newState)
    {
        var changes = new List<FileSystemChangeEventArgs>();

        // Созданные и изменённые
        foreach (var (name, snap) in newState)
        {
            if (!oldState.TryGetValue(name, out var prev))
            {
                changes.Add(new FileSystemChangeEventArgs
                {
                    Kind = ChangeKind.Created,
                    Path = name,
                    IsDirectory = snap.IsDirectory,
                });
            }
            else if (!prev.IsDirectory && prev.Size != snap.Size)
            {
                changes.Add(new FileSystemChangeEventArgs
                {
                    Kind = ChangeKind.Modified,
                    Path = name,
                    IsDirectory = false,
                });
            }
        }

        // Удалённые и переименованные: удалённый+созданный с тем же размером/датой = rename
        var deleted = new List<KeyValuePair<string, Snapshot>>();
        foreach (var (name, snap) in oldState)
        {
            if (!newState.ContainsKey(name))
                deleted.Add(new KeyValuePair<string, Snapshot>(name, snap));
        }

        var renamedFrom = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (oldName, oldSnap) in deleted)
        {
            if (oldSnap.IsDirectory) continue; // каталоги не угадываем как rename
            foreach (var (newName, newSnap) in newState)
            {
                if (oldState.ContainsKey(newName) || renamedFrom.Contains(oldName)) continue;
                if (newSnap.Size == oldSnap.Size && newSnap.Modified == oldSnap.Modified)
                {
                    changes.Add(new FileSystemChangeEventArgs
                    {
                        Kind = ChangeKind.Renamed,
                        Path = newName,
                        OldPath = oldName,
                        IsDirectory = false,
                    });
                    renamedFrom.Add(oldName);
                    break;
                }
            }
        }

        foreach (var (name, snap) in deleted)
        {
            if (renamedFrom.Contains(name)) continue;
            changes.Add(new FileSystemChangeEventArgs
            {
                Kind = ChangeKind.Deleted,
                Path = name,
                IsDirectory = snap.IsDirectory,
            });
        }

        return changes;
    }

    /// <summary>Освобождает таймер.</summary>
    public void Dispose()
    {
        Stop();
    }
}