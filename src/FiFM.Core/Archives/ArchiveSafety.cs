namespace FiFM.Core.Archives;

/// <summary>
/// ARC-07: защита при извлечении архивов — от zip-slip (выход пути записи
/// за целевой каталог через «..», абсолютные пути и буквы дисков) и от
/// zip-bomb (чрезмерный коэффициент сжатия или огромный раскрученный размер).
/// </summary>
public static class ArchiveSafety
{
    /// <summary>Разделение частей пути: «/» и «\».</summary>
    private static readonly char[] PathSeparators = ['/', '\\'];

    /// <summary>
    /// Проверяет имя записи архива на безопасность извлечения.
    /// Возвращает false для: пустых имён, абсолютных путей («/etc/passwd»,
    /// «C:\evil»), UNC-путей («\\server\share»), любых компонент «..»
    /// и имён с недопустимыми символами Windows.
    /// </summary>
    public static bool IsSafeEntryName(string entryName)
    {
        if (string.IsNullOrWhiteSpace(entryName)) return false;

        // Нормализуем разделители для анализа
        var normalized = entryName.Replace('\\', '/');

        // Абсолютный путь (Unix- или Windows-стиль с диском)
        if (normalized.StartsWith('/') || normalized.Length >= 2 && char.IsLetter(normalized[0]) && normalized[1] == ':')
            return false;

        // UNC-путь \\server\share
        if (entryName.StartsWith('\\', StringComparison.Ordinal)) return false;

        // Запрещённые символы Windows в именах записей
        foreach (var c in entryName)
            if (c < ' ' || "|*?<>\"".Contains(c))
                return false;

        // Никаких компонент «..» — главная защита от zip-slip
        foreach (var part in normalized.Split(PathSeparators, StringSplitOptions.RemoveEmptyEntries))
            if (part == "..")
                return false;

        return true;
    }

    /// <summary>
    /// Проверяет результат распаковки на zip-bomb: превышение лимита
    /// раскрученного размера либо коэффициента сжатия.
    /// </summary>
    /// <param name="decompressedBytes">Фактический раскрученный размер.</param>
    /// <param name="compressedBytes">Размер сжатых данных в архиве.</param>
    /// <param name="limits">Лимиты (<see cref="ArchiveLimits.Max"/> по умолчанию).</param>
    /// <returns>null — допустимо; иначе — причина отказа.</returns>
    public static string? CheckBomb(long decompressedBytes, long compressedBytes, ArchiveLimits? limits = null)
    {
        limits ??= ArchiveLimits.Max;

        if (decompressedBytes > limits.MaxDecompressedBytes)
            return $"Распакованный размер {decompressedBytes:N0} байт превышает лимит {limits.MaxDecompressedBytes:N0} (возможна zip-bomb).";

        // Сжатые данные меньше 512 байт — коэффициент не оцениваем (шум заголовков)
        if (compressedBytes >= 512 && decompressedBytes > compressedBytes * limits.MaxCompressionRatio)
            return $"Коэффициент сжатия {decompressedBytes / (double)Math.Max(1, compressedBytes):N0}:1 превышает лимит {limits.MaxCompressionRatio}:1 (возможна zip-bomb).";

        return null;
    }

    /// <summary>
    /// Проверка пары «имя записи + целевой каталог»: путь записи после
    /// объединения с целевым каталогом не должен выходить из него.
    /// Используется как финальный контроль перед записью файла.
    /// </summary>
    public static bool IsUnderDestination(string destinationDir, string entryName)
    {
        if (!IsSafeEntryName(entryName)) return false;

        var dest = Path.GetFullPath(destinationDir);
        if (!dest.EndsWith(Path.DirectorySeparatorChar) && !dest.EndsWith(Path.AltDirectorySeparatorChar))
            dest += Path.DirectorySeparatorChar;

        var target = Path.GetFullPath(Path.Combine(destinationDir, entryName.Replace('/', Path.DirectorySeparatorChar)));
        return target.StartsWith(dest, StringComparison.OrdinalIgnoreCase)
            || string.Equals(target.TrimEnd(Path.DirectorySeparatorChar), dest.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// ARC-07: лимиты защиты от zip-bomb. По умолчанию — консервативные
/// (1 ГБ на запись, 100:1 коэффициент сжатия).
/// </summary>
public sealed record ArchiveLimits
{
    /// <summary>Максимальный раскрученный размер одной записи, байт.</summary>
    public long MaxDecompressedBytes { get; init; } = 1L * 1024 * 1024 * 1024;

    /// <summary>Максимальный допустимый коэффициент сжатия (распаковано/сжато).</summary>
    public int MaxCompressionRatio { get; init; } = 100;

    /// <summary>Лимиты по умолчанию.</summary>
    public static ArchiveLimits Max { get; } = new();

    /// <summary>Лимиты без ограничений (для доверенных архивов).</summary>
    public static ArchiveLimits Unlimited { get; } = new()
    {
        MaxDecompressedBytes = long.MaxValue,
        MaxCompressionRatio = int.MaxValue,
    };
}