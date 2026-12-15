namespace FiFM.Core;

/// <summary>
/// Временная панель (PNL-12): гистограмма активности по датам модификации
/// файлов каталога — помесячные «периоды» с количеством файлов и суммарным
/// размером. Работает через <see cref="IFileSystem"/>, поэтому применим и к
/// сетевым провайдерам.
/// </summary>
public sealed class TimelineService(IFileSystem fs)
{
    /// <summary>Максимум периодов, чтобы не строиться на «всё время».</summary>
    public const int MaxPeriods = 120;

    /// <summary>Один период (месяц) гистограммы.</summary>
    /// <param name="Year">Год.</param>
    /// <param name="Month">Месяц 1–12.</param>
    /// <param name="FileCount">Число файлов, модифицированных в периоде.</param>
    /// <param name="TotalBytes">Суммарный размер этих файлов.</param>
    public sealed record Period(int Year, int Month, int FileCount, long TotalBytes)
    {
        /// <summary>Подпись вида «2026-02».</summary>
        public string Label => $"{Year:D4}-{Month:D2}";
    }

    /// <summary>
    /// Строит гистограмму по файлам каталога <paramref name="path"/> за последние
    /// <paramref name="periods"/> месяцев (включая текущий), от старых к новым.
    /// </summary>
    /// <param name="path">Каталог (рекурсивно не заглядываем — только первый уровень).</param>
    /// <param name="periods">Число месяцев; ограничено <see cref="MaxPeriods"/>.</param>
    /// <param name="showHidden">Показывать скрытые файлы.</param>
    public IReadOnlyList<Period> Build(string path, int periods = 24, bool showHidden = true)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (periods <= 0) throw new ArgumentOutOfRangeException(nameof(periods));
        periods = Math.Min(periods, MaxPeriods);

        var now = DateTime.Now;
        var buckets = new Dictionary<(int, int), (int Count, long Bytes)>();
        // Нижняя граница окна: первый день месяца (текущий минус periods-1 месяцев).
        var windowStart = new DateTime(now.Year, now.Month, 1).AddMonths(-(periods - 1));

        var options = new DirectoryListOptions(ShowHidden: showHidden);
        foreach (var entry in fs.ListDirectory(path, options))
        {
            if (entry.IsParent || entry.IsDirectory) continue;
            var when = entry.Modified;
            // Отбрасываем файлы старше окна.
            if (when < windowStart) continue;
            var key = (when.Year, when.Month);
            if (buckets.TryGetValue(key, out var current))
                buckets[key] = (current.Count + 1, current.Bytes + entry.Size);
            else
                buckets[key] = (1, entry.Size);
        }

        var result = new List<Period>(periods);
        for (var i = 0; i < periods; i++)
        {
            var month = windowStart.AddMonths(i);
            if (buckets.TryGetValue((month.Year, month.Month), out var b))
                result.Add(new Period(month.Year, month.Month, b.Count, b.Bytes));
            else
                result.Add(new Period(month.Year, month.Month, 0, 0));
        }
        return result;
    }
}