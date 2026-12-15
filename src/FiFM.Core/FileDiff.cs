namespace FiFM.Core;

/// <summary>Тип строки в результат построчного сравнения.</summary>
public enum DiffLineKind
{
    /// <summary>Строка совпадает в обоих файлах.</summary>
    Same,

    /// <summary>Строка добавлена (есть только справа).</summary>
    Added,

    /// <summary>Строка удалена (есть только слева).</summary>
    Removed,
}

/// <summary>Одна строка результата diff.</summary>
public sealed record DiffLine(DiffLineKind Kind, string Text, int LeftNumber, int RightNumber);

/// <summary>
/// Результат бинарного сравнения файлов (DIFF-02): совпадение до конца
/// либо первая differing позиция с байтами слева/справа.
/// </summary>
/// <param name="Identical">true — содержимое идентично.</param>
/// <param name="Offset">Позиция первого расхождения в байтах (0 если идентичны).</param>
/// <param name="LeftByte">Байт левого файла в позиции расхождения.</param>
/// <param name="RightByte">Байт правого файла в позиции расхождения.</param>
/// <param name="Truncated">true — сравнение остановлено по лимиту размера.</param>
public sealed record BinaryDiffResult(
    bool Identical,
    long Offset,
    byte LeftByte,
    byte RightByte,
    bool Truncated);

/// <summary>
/// Построчное сравнение двух текстов алгоритмом LCS
/// (аналог mcdiff: показывает добавленные и удалённые строки).
/// </summary>
public static class FileDiff
{
    /// <summary>
    /// Ограничение на число строк в каждом файле для LCS-таблицы
    /// (защита памяти: 2000×2000 целых ≈ 16 МБ). Строки сверх лимита отбрасываются.
    /// </summary>
    public const int MaxLines = 2000;

    /// <summary>Сравнивает два текста построчно.</summary>
    public static IReadOnlyList<DiffLine> Diff(string leftText, string rightText)
    {
        var left = SplitLines(leftText);
        var right = SplitLines(rightText);

        int n = left.Count, m = right.Count;

        // LCS-таблица (снизу вверх): lcs[i,j] — длина общего подпоследовствия
        // строк left[i..] и right[j..]
        var lcs = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
                lcs[i, j] = left[i] == right[j]
                    ? lcs[i + 1, j + 1] + 1
                    : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        // Восстановление пути и построение результата
        var result = new List<DiffLine>(n + m);
        int x = 0, y = 0;
        while (x < n && y < m)
        {
            if (left[x] == right[y])
            {
                result.Add(new DiffLine(DiffLineKind.Same, left[x], x + 1, y + 1));
                x++; y++;
            }
            else if (lcs[x + 1, y] >= lcs[x, y + 1])
            {
                result.Add(new DiffLine(DiffLineKind.Removed, left[x], x + 1, 0));
                x++;
            }
            else
            {
                result.Add(new DiffLine(DiffLineKind.Added, right[y], 0, y + 1));
                y++;
            }
        }
        while (x < n)
        {
            result.Add(new DiffLine(DiffLineKind.Removed, left[x], x + 1, 0));
            x++;
        }
        while (y < m)
        {
            result.Add(new DiffLine(DiffLineKind.Added, right[y], 0, y + 1));
            y++;
        }
        return result;
    }

    /// <summary>
    /// Сравнивает два файла через файловую систему (текст декодируется как UTF-8,
    /// при ошибке — как ANSI; файлы больше <paramref name="maxBytes"/> обрезаются).
    /// </summary>
    public static IReadOnlyList<DiffLine> DiffFiles(
        IFileSystem fs, string leftPath, string rightPath, long maxBytes = 1024 * 1024)
        => Diff(ReadText(fs, leftPath, maxBytes), ReadText(fs, rightPath, maxBytes));

    /// <summary>
    /// Сравнивает два файла на РАЗНЫХ файловых системах (DIFF-01: левая и правая
    /// панели могут использовать разные ФС — локальный диск, FTP и т.д.).
    /// </summary>
    public static IReadOnlyList<DiffLine> DiffFiles(
        IFileSystem leftFs, string leftPath, IFileSystem rightFs, string rightPath, long maxBytes = 1024 * 1024)
        => Diff(ReadText(leftFs, leftPath, maxBytes), ReadText(rightFs, rightPath, maxBytes));

    /// <summary>
    /// Бинарное сравнение двух файлов (DIFF-02): потоковое чтение без загрузки
    /// файла целиком. При первом расхождении возвращает его позицию и байты
    /// слева/справа. Если байты совпадают, но длины файлов различаются —
    /// файлы считаются отличающимися (расхождение в «хвосте» более длинного).
    /// </summary>
    public static BinaryDiffResult DiffFilesBinary(
        IFileSystem fs, string leftPath, string rightPath, long maxBytes = 64L * 1024 * 1024)
    {
        var left = fs.OpenRead(leftPath);
        var right = fs.OpenRead(rightPath);
        using (left)
        using (right)
            return DiffBinaryStreams(left, right, maxBytes);
    }

    /// <summary>
    /// Бинарное сравнение потоков двух РАЗНЫХ файловых систем (DIFF-01):
    /// левый и правый потоки могут открываться на разных ФС.
    /// </summary>
    public static BinaryDiffResult DiffFilesBinary(
        IFileSystem leftFs, string leftPath, IFileSystem rightFs, string rightPath, long maxBytes = 64L * 1024 * 1024)
    {
        var left = leftFs.OpenRead(leftPath);
        var right = rightFs.OpenRead(rightPath);
        using (left)
        using (right)
            return DiffBinaryStreams(left, right, maxBytes);
    }

    /// <summary>Ядро бинарного сравнения: потоковое чтение чанками до первого расхождения.</summary>
    private static BinaryDiffResult DiffBinaryStreams(Stream left, Stream right, long maxBytes)
    {
        const int chunk = 64 * 1024;
        {
            // PERF-04: буферы чанков из пула ARRAY — сравнение без лишних аллокаций
            var leftBuf = System.Buffers.ArrayPool<byte>.Shared.Rent(chunk);
            var rightBuf = System.Buffers.ArrayPool<byte>.Shared.Rent(chunk);
            try
            {
            long offset = 0;
            long read = 0;
            long totalLeft = 0;
            long totalRight = 0;
            while (true)
            {
                int nLeft = ReadChunk(left, leftBuf, chunk);
                int nRight = ReadChunk(right, rightBuf, chunk);
                totalLeft += nLeft;
                totalRight += nRight;
                int n = Math.Min(nLeft, nRight);

                // Сравнение только в пределах более короткого чанка.
                if (n > 0)
                {
                    int diff = FirstDifference(leftBuf, rightBuf, n);
                    if (diff < n)
                        return new BinaryDiffResult(false, offset + diff,
                            leftBuf[diff], rightBuf[diff], Truncated: false);
                }

                read += n;
                offset += n;

                // Короткий файл исчерпан — расхождение: первый байт «хвоста»
                // длинного файла (позиция offset = конец короткого, индекс n).
                if (nLeft < nRight)
                    return new BinaryDiffResult(false, offset, 0, rightBuf[n], Truncated: false);
                if (nRight < nLeft)
                    return new BinaryDiffResult(false, offset, leftBuf[n], 0, Truncated: false);

                // Чанки одинаковой длины — двигаемся дальше.
                if (nLeft == 0 && nRight == 0)
                {
                    // Оба файла прочитаны: если длины различались — расхождение
                    // в «хвосте» более длинного (байты не совпадают: один файл
                    // закончился, другой — нет; Offset = конец короткого).
                    if (totalLeft != totalRight)
                        return new BinaryDiffResult(false, offset, 0, 0, Truncated: false);
                    return new BinaryDiffResult(true, 0, 0, 0, Truncated: false);
                }
                if (read >= maxBytes)
                    return new BinaryDiffResult(true, 0, 0, 0, Truncated: true);
            }
            }
            finally
            {
                System.Buffers.ArrayPool<byte>.Shared.Return(leftBuf);
                System.Buffers.ArrayPool<byte>.Shared.Return(rightBuf);
            }
        }
    }

    /// <summary>Читает порцию данных (не более <paramref name="maxLength"/> байт); возвращает 0 при достижении конца потока.</summary>
    private static int ReadChunk(Stream stream, byte[] buffer, int maxLength)
    {
        int total = 0;
        while (total < maxLength)
        {
            int read = stream.Read(buffer.AsSpan(total, maxLength - total));
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    /// <summary>Индекс первого отличающегося байта в пределах первых <paramref name="length"/> байтов.</summary>
    private static int FirstDifference(byte[] a, byte[] b, int length)
    {
        for (int i = 0; i < length; i++)
            if (a[i] != b[i]) return i;
        return length;
    }

    /// <summary>Чтение текста файла с обрезкой по размеру.</summary>
    private static string ReadText(IFileSystem fs, string path, long maxBytes)
    {
        var bytes = fs.ReadAllBytes(path);
        bool truncated = bytes.LongLength > maxBytes;
        if (truncated) bytes = bytes.AsSpan(0, (int)maxBytes).ToArray();
        var text = Decode(bytes);
        return truncated ? text + "\n… (файл обрезан)" : text;
    }

    /// <summary>Декодирование байтов: строгий UTF-8, при ошибке — ANSI.</summary>
    private static string Decode(byte[] bytes)
    {
        try
        {
            return new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (System.Text.DecoderFallbackException)
        {
            return System.Text.Encoding.Default.GetString(bytes);
        }
    }

    /// <summary>Разбиение текста на строки с нормализацией переносов; пустой хвост отбрасывается.</summary>
    private static List<string> SplitLines(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0)
            lines.RemoveAt(lines.Count - 1);
        if (lines.Count > MaxLines) lines = lines.GetRange(0, MaxLines);
        return lines;
    }
}