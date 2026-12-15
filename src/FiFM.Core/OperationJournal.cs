namespace FiFM.Core;

/// <summary>Запись журнала операций.</summary>
public sealed class JournalEntry
{
    /// <summary>Уникальный идентификатор записи.</summary>
    public required int Id { get; init; }

    /// <summary>Название операции (как в диалоге/очереди).</summary>
    public required string Title { get; init; }

    /// <summary>Момент завершения операции.</summary>
    public required DateTime Timestamp { get; init; }

    /// <summary>Действие отмены (null — операцию нельзя отменить).</summary>
    public Action? UndoAction { get; init; }

    /// <summary>Человекочитаемое описание отмены.</summary>
    public string? UndoDescription { get; init; }

    /// <summary>Можно ли отменить запись.</summary>
    public bool CanUndo => UndoAction is not null;

    /// <summary>Краткое представление для списка журнала.</summary>
    public override string ToString() =>
        $"{Timestamp:HH:mm:ss}  {Title}{(CanUndo ? "  [undo]" : string.Empty)}";
}

/// <summary>
/// Журнал операций с поддержкой отмены (Undo) — OPS-05.
/// Хранит последние завершённые операции (кольцевой буфер), каждая может нести
/// действие отмены. UndoLast отменяет последнюю отменяемую операцию.
/// </summary>
/// <remarks>
/// Потокобезопасен (lock). Глубина буфера настраивается; по умолчанию 100 записей.
/// Событие <see cref="Recorded"/> позволяет UI обновлять меню «Отменить».
/// </remarks>
public sealed class OperationJournal
{
    private readonly object _gate = new();
    private readonly LinkedList<JournalEntry> _entries = new();
    private readonly int _capacity;
    private int _nextId;

    /// <summary>Происходит при добавлении записи в журнал.</summary>
    public event Action<JournalEntry>? Recorded;

    /// <summary>Происходит при отмене операции.</summary>
    public event Action<JournalEntry>? Undone;

    /// <summary>Максимальное число хранимых записей.</summary>
    public int Capacity => _capacity;

    /// <summary>Снимок записей: свежие первыми.</summary>
    public IReadOnlyList<JournalEntry> Entries
    {
        get
        {
            lock (_gate) return _entries.ToList();
        }
    }

    /// <summary>Создаёт журнал заданной глубины.</summary>
    /// <param name="capacity">Число записей в кольцевом буфере (по умолчанию 100).</param>
    public OperationJournal(int capacity = 100)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    /// <summary>Регистрирует завершённую операцию. Возвращает запись журнала.</summary>
    public JournalEntry Record(string title, Action? undoAction = null, string? undoDescription = null)
    {
        var entry = new JournalEntry
        {
            Id = System.Threading.Interlocked.Increment(ref _nextId),
            Title = title,
            Timestamp = DateTime.Now,
            UndoAction = undoAction,
            UndoDescription = undoDescription,
        };

        lock (_gate)
        {
            _entries.AddFirst(entry);
            while (_entries.Count > _capacity)
                _entries.RemoveLast();
        }

        Recorded?.Invoke(entry);
        return entry;
    }

    /// <summary>Отменяет последнюю отменяемую операцию. Возвращает запись или null.</summary>
    /// <exception cref="InvalidOperationException">Действие отмены бросило исключение.</exception>
    public JournalEntry? UndoLast()
    {
        JournalEntry? target = null;
        lock (_gate)
        {
            foreach (var e in _entries)
            {
                if (e.CanUndo) { target = e; break; }
            }
            if (target is not null) _entries.Remove(target);
        }

        if (target is null) return null;

        target.UndoAction!(); // ошибки пробрасываем вызывающему
        Undone?.Invoke(target);
        return target;
    }

    /// <summary>Есть ли отменяемая операция.</summary>
    public bool CanUndoLast
    {
        get
        {
            lock (_gate)
            {
                foreach (var e in _entries)
                    if (e.CanUndo) return true;
                return false;
            }
        }
    }

    /// <summary>Очищает журнал.</summary>
    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }
}