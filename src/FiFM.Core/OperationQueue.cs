namespace FiFM.Core;

/// <summary>Статус операции в очереди.</summary>
public enum OperationStatus
{
    /// <summary>В очереди, не запущена.</summary>
    Queued,
    /// <summary>Выполняется.</summary>
    Running,
    /// <summary>Пауза (OPS-02): выполняется до ближайшей точки проверки.</summary>
    Paused,
    /// <summary>Успешно завершена.</summary>
    Completed,
    /// <summary>Завершена с ошибкой (исчерпаны попытки или отмена не сработала).</summary>
    Failed,
    /// <summary>Отменена пользователем.</summary>
    Cancelled,
}

/// <summary>Элемент очереди фоновых операций (OPS-01).</summary>
public sealed class OperationItem
{
    private static int _nextId;

    /// <summary>Уникальный идентификатор операции.</summary>
    public int Id { get; }

    /// <summary>Заголовок для отображения (имя файла, описание).</summary>
    public string Title { get; }

    internal Func<CancellationToken, IProgress<OperationProgress>, Task> Work { get; }

    /// <summary>Число выполненных попыток (включая текущую).</summary>
    public int Attempts { get; internal set; }

    /// <summary>Максимум попыток; по умолчанию 1 (без повтора).</summary>
    public int MaxAttempts { get; }

    /// <summary>Текущий статус.</summary>
    public OperationStatus Status { get; internal set; } = OperationStatus.Queued;

    /// <summary>Ошибка последней попытки (null, если ошибки не было).</summary>
    public Exception? Error { get; internal set; }

    /// <summary>Последний отчёт прогресса операции.</summary>
    public OperationProgress? Progress { get; internal set; }

    private readonly CancellationTokenSource _cts = new();
    // Пауза (OPS-02): ненулевой TCS = операция на паузе; Resume фиксирует результат
    private TaskCompletionSource<bool>? _pauseTcs;

    internal OperationItem(string title, int maxAttempts,
        Func<CancellationToken, IProgress<OperationProgress>, Task> work)
    {
        Id = Interlocked.Increment(ref _nextId);
        Title = title;
        MaxAttempts = Math.Max(1, maxAttempts);
        Work = work;
    }

    /// <summary>Токен отмены текущей попытки.</summary>
    public CancellationToken CancellationToken => _cts.Token;

    /// <summary>Запрашивает отмену операции (идемпотентно).</summary>
    public void Cancel() => _cts.Cancel();

    /// <summary>Ставит операцию на паузу (OPS-02).</summary>
    public void Pause()
    {
        _pauseTcs ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>Снимает с паузы (OPS-02).</summary>
    public void Resume() => _pauseTcs?.TrySetResult(true);

    /// <summary>Задача-барьер паузы: завершена, если паузы нет или снята.</summary>
    internal Task PauseGate => _pauseTcs?.Task ?? Task.CompletedTask;
}

/// <summary>Отчёт о ходе выполнения операции (OPS-01/OPS-08).</summary>
/// <param name="Processed">Обработано элементов/байтов.</param>
/// <param name="Total">Всего элементов/байтов (0 — неизвестно).</param>
/// <param name="CurrentName">Текущий элемент (файл и т.п.).</param>
public readonly record struct OperationProgress(long Processed, long Total, string CurrentName);

/// <summary>
/// Очередь фоновых операций (OPS-01): последовательное выполнение с отменой,
/// повтором и прогрессом. UI-поток не блокируется; события приходят
/// из фонового потока — обработчики в UI должны маршаливаться.
/// </summary>
public sealed class OperationQueue : IDisposable
{
    private readonly List<OperationItem> _items = new();
    private readonly object _gate = new();
    private Task? _worker;
    private readonly CancellationTokenSource _shutdown = new();
    private bool _disposed;

    /// <summary>Операция добавлена в очередь.</summary>
    public event Action<OperationItem>? Enqueued;

    /// <summary>Операция началась.</summary>
    public event Action<OperationItem>? Started;

    /// <summary>Операция завершилась (успех/ошибка/отмена).</summary>
    public event Action<OperationItem>? Finished;

    /// <summary>Все элементы очереди (копия).</summary>
    public IReadOnlyList<OperationItem> Items
    {
        get { lock (_gate) return _items.ToList(); }
    }

    /// <summary>true, пока идёт фоновый обработчик очереди.</summary>
    public bool IsRunning
    {
        get { lock (_gate) return _worker is { IsCompleted: false }; }
    }

    /// <summary>Добавляет операцию в очередь. Повторы — не более <paramref name="maxAttempts"/>.</summary>
    public OperationItem Enqueue(string title, Func<CancellationToken, IProgress<OperationProgress>, Task> work,
        int maxAttempts = 1)
    {
        ArgumentNullException.ThrowIfNull(work);
        var item = new OperationItem(title, maxAttempts, work);
        lock (_gate)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(OperationQueue));
            _items.Add(item);
        }
        Enqueued?.Invoke(item);
        EnsureWorker();
        return item;
    }

    /// <summary>Отменяет операцию (только текущая/очередь — статус Cancelled).</summary>
    public void Cancel(OperationItem item)
    {
        lock (_gate)
        {
            if (item.Status == OperationStatus.Queued)
            {
                item.Status = OperationStatus.Cancelled;
                Finished?.Invoke(item);
                return;
            }
        }
        item.Cancel();
        item.Resume(); // снимаем паузу, чтобы воркер не завис на барьере
    }

    /// <summary>Отменяет все незавершённые операции.</summary>
    public void CancelAll()
    {
        List<OperationItem> snapshot;
        lock (_gate) snapshot = _items.ToList();
        foreach (var item in snapshot)
        {
            if (item.Status is OperationStatus.Queued or OperationStatus.Running or OperationStatus.Paused)
                Cancel(item);
        }
    }

    private void EnsureWorker()
    {
        lock (_gate)
        {
            if (_worker is { IsCompleted: false } || _disposed) return;
            _worker = Task.Run(() => ProcessLoopAsync(_shutdown.Token));
        }
    }

    private async Task ProcessLoopAsync(CancellationToken shutdown)
    {
        while (!shutdown.IsCancellationRequested)
        {
            OperationItem? item = null;
            lock (_gate)
            {
                // Берём первую незавершённую операцию
                item = _items.FirstOrDefault(i =>
                    i.Status is OperationStatus.Queued or OperationStatus.Paused);
                if (item is not null)
                {
                    item.Status = OperationStatus.Running;
                    Started?.Invoke(item);
                }
            }
            if (item is null) return; // очередь пуста — обработчик завершится

            try
            {
                await RunItemAsync(item, shutdown).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Обработчик не должен падать из-за одной операции
                item.Error = ex;
                item.Status = OperationStatus.Failed;
                Finished?.Invoke(item);
            }
        }
    }

    private async Task RunItemAsync(OperationItem item, CancellationToken shutdown)
    {
        var progress = new ProgressBridge(item);
        while (true)
        {
            item.Attempts++;
            try
            {
                // Пауза (OPS-02): ждём Resume перед попыткой
                await item.PauseGate.ConfigureAwait(false);
                await item.Work(item.CancellationToken, progress).ConfigureAwait(false);
                item.Status = OperationStatus.Completed;
                Finished?.Invoke(item);
                return;
            }
            catch (Exception ex)
            {
                item.Error = ex;
                // Отмена пользователем — не ошибка
                if (item.CancellationToken.IsCancellationRequested)
                {
                    item.Status = OperationStatus.Cancelled;
                    Finished?.Invoke(item);
                    return;
                }
                // Повтор, если попытки не исчерпаны и очередь не останавливается
                if (item.Attempts < item.MaxAttempts && !shutdown.IsCancellationRequested)
                    continue;
                item.Status = OperationStatus.Failed;
                Finished?.Invoke(item);
                return;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _shutdown.Cancel();
        CancelAll();
        try { _worker?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { /* игнорируем */ }
        _shutdown.Dispose();
    }

    /// <summary>Мост IProgress → отчёт внутри элемента очереди.</summary>
    private sealed class ProgressBridge : IProgress<OperationProgress>
    {
        private readonly OperationItem _item;
        public ProgressBridge(OperationItem item) => _item = item;
        public void Report(OperationProgress value) => _item.Progress = value;
    }
}