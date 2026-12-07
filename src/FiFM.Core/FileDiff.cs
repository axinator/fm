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