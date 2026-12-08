namespace FiFM.Core;

/// <summary>
/// Снимок прогресса операции (OPS-08): два уровня (общий и текущего файла),
/// скорость и оценка оставшегося времени (ETA).
/// </summary>
/// <param name="ProcessedBytes">Всего обработано байт с начала операции.</param>
/// <param name="TotalBytes">Всего байт (0 — неизвестно).</param>
/// <param name="CurrentName">Имя текущего файла/элемента.</param>
/// <param name="CurrentFileProcessed">Байт обработано в текущем файле (-1 — неизвестно).</param>
/// <param name="CurrentFileTotal">Байт всего в текущем файле (-1 — неизвестно).</param>
/// <param name="BytesPerSecond">Средняя скорость с начала операции (байт/с; 0 — ещё не вычислена).</param>
/// <param name="Eta">Оценка оставшегося времени (null — неизвестна или готово).</param>
public readonly record struct OperationProgressSnapshot(
    long ProcessedBytes,
    long TotalBytes,
    string CurrentName,
    long CurrentFileProcessed,
    long CurrentFileTotal,
    double BytesPerSecond,
    TimeSpan? Eta)
{
    /// <summary>Доля общего прогресса 0..1 (1, если общий объём неизвестен).</summary>
    public double OverallFraction =>
        TotalBytes <= 0 ? 1 : Math.Clamp((double)ProcessedBytes / TotalBytes, 0, 1);

    /// <summary>Доля прогресса текущего файла 0..1 (1, если неизвестно).</summary>
    public double CurrentFileFraction =>
        CurrentFileTotal <= 0 ? 1 : Math.Clamp((double)CurrentFileProcessed / CurrentFileTotal, 0, 1);
}

/// <summary>
/// Трекер прогресса с вычислением скорости и ETA (OPS-08).
/// Скорость — линейная между стартом и последним отчётом: устойчива к
/// кратковременным всплескам и не зависит от числа измерений.
/// Время берётся из внедряемых часов — детерминированное тестирование.
/// </summary>
public sealed class ProgressTracker
{
    private readonly Func<long> _nowMs;
    private long _startMs = -1;
    private long _totalBytes;
    private long _lastProcessed;
    private long _currentFileProcessed = -1;
    private long _currentFileTotal = -1;
    private string _currentName = string.Empty;

    /// <summary>Создаёт трекер; <paramref name="nowMs"/> — часы в мс (для тестов подменяются).</summary>
    public ProgressTracker(Func<long>? nowMs = null)
    {
        _nowMs = nowMs ?? (() => Environment.TickCount64);
    }

    /// <summary>Начало операции: фиксирует старт и общий объём (0 — неизвестен).</summary>
    public void Begin(long totalBytes)
    {
        _totalBytes = Math.Max(0, totalBytes);
        _startMs = _nowMs();
        _lastProcessed = 0;
        _currentFileProcessed = 0;
        _currentFileTotal = -1;
        _currentName = string.Empty;
    }

    /// <summary>
    /// Отчёт о прогрессе. <paramref name="processedBytes"/> — накопительно с начала
    /// операции; параметры текущего файла опциональны (-1 — не измеряется).
    /// </summary>
    public void Report(long processedBytes, string? currentName = null,
        long currentFileProcessed = -1, long currentFileTotal = -1)
    {
        if (_startMs < 0) Begin(totalBytes: 0); // ленивый старт при пропуске Begin
        _lastProcessed = Math.Max(0, processedBytes);
        if (currentName is not null) _currentName = currentName;
        if (currentFileProcessed >= 0) _currentFileProcessed = currentFileProcessed;
        if (currentFileTotal >= 0) _currentFileTotal = currentFileTotal;
    }

    /// <summary>Текущий снимок прогресса (скорость и ETA — на момент вызова).</summary>
    public OperationProgressSnapshot Snapshot()
    {
        var now = _nowMs();
        var elapsedMs = _startMs < 0 ? 0 : now - _startMs;

        double bytesPerSecond = 0;
        TimeSpan? eta = null;
        if (elapsedMs > 0 && _lastProcessed > 0)
        {
            bytesPerSecond = _lastProcessed * 1000.0 / elapsedMs;
            if (_totalBytes > 0 && _lastProcessed < _totalBytes)
                eta = TimeSpan.FromTicks((long)((_totalBytes - _lastProcessed) / bytesPerSecond * TimeSpan.TicksPerSecond));
        }

        return new OperationProgressSnapshot(
            _lastProcessed, _totalBytes, _currentName,
            _currentFileProcessed, _currentFileTotal,
            bytesPerSecond, eta);
    }

    /// <summary>Сброс (новая операция).</summary>
    public void Reset()
    {
        _startMs = -1;
        _totalBytes = 0;
        _lastProcessed = 0;
        _currentFileProcessed = -1;
        _currentFileTotal = -1;
        _currentName = string.Empty;
    }
}