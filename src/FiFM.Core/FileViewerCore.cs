using System.Text;

namespace FiFM.Core;

/// <summary>
/// Определение кодировки текстового файла по первым байтам:
/// BOM (UTF-8/UTF-16/UTF-32), затем строгая проверка UTF-8, иначе ANSI.
/// </summary>
public static class EncodingDetector
{
    // Строгий UTF-8: бросает исключение на невалидных последовательностях
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>
    /// Определяет кодировку по выборке байтов (обычно первые несколько КБ).
    /// </summary>
    public static Encoding Detect(byte[] sample)
    {
        ArgumentNullException.ThrowIfNull(sample);

        // UTF-8 BOM: EF BB BF
        if (HasPrefix(sample, 0xEF, 0xBB, 0xBF)) return Encoding.UTF8;
        // UTF-32 LE BOM: FF FE 00 00 (отличаем от UTF-16 LE)
        if (HasPrefix(sample, 0xFF, 0xFE, 0x00, 0x00)) return Encoding.UTF32;
        // UTF-32 BE BOM: 00 00 FE FF
        if (HasPrefix(sample, 0x00, 0x00, 0xFE, 0xFF)) return new UTF32Encoding(bigEndian: true, byteOrderMark: true);
        // UTF-16 LE BOM: FF FE
        if (HasPrefix(sample, 0xFF, 0xFE)) return Encoding.Unicode;
        // UTF-16 BE BOM: FE FF
        if (HasPrefix(sample, 0xFE, 0xFF)) return Encoding.BigEndianUnicode;

        // Без BOM: валидный UTF-8?
        if (IsValidUtf8(sample)) return Encoding.UTF8;

        // Иначе считаем ANSI (системная кодировка по умолчанию)
        return Encoding.Default;
    }

    /// <summary>Проверяет, начинаются ли данные с указанных байтов.</summary>
    private static bool HasPrefix(byte[] data, params byte[] prefix)
    {
        if (data.Length < prefix.Length) return false;
        for (int i = 0; i < prefix.Length; i++)
            if (data[i] != prefix[i]) return false;
        return true;
    }

    /// <summary>Строгая проверка валидности UTF-8.</summary>
    private static bool IsValidUtf8(byte[] data)
    {
        try
        {
            StrictUtf8.GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    /// <summary>Проверяет наличие BOM (метки порядка байтов) в начале данных.</summary>
    public static bool HasBom(byte[] sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        return HasPrefix(sample, 0xEF, 0xBB, 0xBF)        // UTF-8
            || HasPrefix(sample, 0xFF, 0xFE, 0x00, 0x00) // UTF-32 LE
            || HasPrefix(sample, 0x00, 0x00, 0xFE, 0xFF) // UTF-32 BE
            || HasPrefix(sample, 0xFF, 0xFE)              // UTF-16 LE
            || HasPrefix(sample, 0xFE, 0xFF);             // UTF-16 BE
    }
}

/// <summary>
/// Эвристика «бинарный ли файл»: наличие NUL-байта или высокая доля
/// непечатных управляющих символов в выборке.
/// </summary>
public static class BinaryDetector
{
    /// <summary>Сколько первых байтов анализировать.</summary>
    public const int SampleSize = 8192;

    /// <summary>Порог доли непечатных символов для признания бинарным.</summary>
    public const double NonPrintableThreshold = 0.10;

    /// <summary>Возвращает true, если выборка байтов похожа на бинарные данные.</summary>
    public static bool IsBinary(byte[] sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        int check = Math.Min(sample.Length, SampleSize);
        if (check == 0) return false;

        int nonPrintable = 0;
        for (int i = 0; i < check; i++)
        {
            byte b = sample[i];
            if (b == 0) return true; // NUL — достоверный признак бинарного файла
            // Управляющие символы кроме общих пробельных (\t \n \v \f \r)
            if (b < 0x20 && b is not (>= 0x09 and <= 0x0D)) nonPrintable++;
        }
        return (double)nonPrintable / check > NonPrintableThreshold;
    }
}

/// <summary>
///Hex-дамп: представление байтов в классическом виде
/// «смещение + шестнадцатеричные байты + ASCII-столбец» (стиль xxd).
/// </summary>
public static class HexDump
{
    /// <summary>Число байтов в строке дампа.</summary>
    public const int BytesPerLine = 16;

    /// <summary>
    /// Формирует строки hex-дампа по первым <paramref name="maxBytes"/> байтам данных.
    /// </summary>
    public static IReadOnlyList<string> Format(byte[] data, int maxBytes = 64 * 1024)
    {
        ArgumentNullException.ThrowIfNull(data);
        var lines = new List<string>();
        int len = Math.Min(data.Length, maxBytes);

        for (int off = 0; off < len; off += BytesPerLine)
        {
            var hex = new StringBuilder();
            var ascii = new StringBuilder();
            for (int j = 0; j < BytesPerLine; j++)
            {
                if (off + j < len)
                {
                    byte b = data[off + j];
                    hex.Append(b.ToString("X2")).Append(' ');
                    ascii.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
                }
                else
                {
                    hex.Append("   "); // пробелы вместо недостающих байтов
                    ascii.Append(' ');
                }
                if (j == 7) hex.Append(' '); // разделительная просвет в середине (как в xxd)
            }
            lines.Add($"{off:X8}  {hex.ToString().TrimEnd()} |{ascii}|");
        }
        return lines;
    }
}

/// <summary>
/// Результат чтения файла для просмотрщика: текст, определённая кодировка,
/// признак обрезки (файл больше лимита) и признак бинарности.
/// </summary>
/// <param name="Text">Декодированный текст (не более лимита).</param>
/// <param name="Encoding">Определённая кодировка.</param>
/// <param name="Truncated">Файл обрезан (прочитан не весь).</param>
/// <param name="IsBinary">Файл похож на бинарный.</param>
/// <param name="HasBom">Файл начинался с BOM (для корректного сохранения).</param>
public sealed record TextPreview(string Text, Encoding Encoding, bool Truncated, bool IsBinary, bool HasBom);

/// <summary>
/// Потоковое чтение файла для просмотрщика: читает чанками до заданного
/// лимита байтов (не загружает большой файл целиком), определяет кодировку
/// и бинарность по первым байтам.
/// </summary>
public static class ChunkedTextReader
{
    /// <summary>Размер чанка чтения (байты).</summary>
    public const int ChunkSize = 64 * 1024;

    /// <summary>Лимит чтения по умолчанию (1 МБ).</summary>
    public const int DefaultMaxBytes = 1024 * 1024;

    /// <summary>
    /// Читает файл чанками до <paramref name="maxBytes"/> байтов, декодирует
    /// текст в определённой кодировке и определяет бинарность.
    /// Использует локальную ФС (для совместимости со старым API).
    /// </summary>
    public static TextPreview Read(string path, int maxBytes = DefaultMaxBytes)
        => Read(new RealFileSystem(), path, maxBytes);

    /// <summary>
    /// Читает файл через указанный провайдер ФС (VFS-01: просмотрщик
    /// работает только через IFileSystem, без прямых System.IO вызовов).
    /// </summary>
    public static TextPreview Read(IFileSystem fs, string path, int maxBytes = DefaultMaxBytes)
    {
        using var stream = fs.OpenRead(path);

        // Выборка для определения кодировки/бинарности (для потоков без длины — SampleSize;
        // хвост нулями не дополняем, иначе ложные срабатывания детекторов на малых файлах)
        int headerLen = SampleSize;
        if (stream.CanSeek) headerLen = (int)Math.Min(SampleSize, stream.Length);
        var header = new byte[headerLen];
        ReadFull(stream, header, 0, header.Length);

        var encoding = EncodingDetector.Detect(header);
        bool binary = BinaryDetector.IsBinary(header);

        // Возврат к началу: выборка продвинула Position
        if (stream.CanSeek) stream.Seek(0, SeekOrigin.Begin);

        // Чтение чанками до лимита
        var buffer = new byte[maxBytes];
        int total = 0;
        while (total < maxBytes)
        {
            int n = stream.Read(buffer, total, maxBytes - total);
            if (n == 0) break; // конец файла
            total += n;
        }

        // Обрезанность: потоки без CanSeek считаем обрезанными при полном лимите
        bool truncated = stream.CanSeek
            ? stream.Position < stream.Length
            : total >= maxBytes;
        string text = encoding.GetString(buffer, 0, total);
        // GetString не отбрасывает BOM автоматически — снимаем его вручную
        if (text.Length > 0 && text[0] == '\uFEFF') text = text.Substring(1);
        bool hasBom = EncodingDetector.HasBom(header);
        return new TextPreview(text, encoding, truncated, binary, hasBom);
    }

    /// <summary>
    /// Читает не более <paramref name="maxBytes"/> первых байтов файла (для hex-режима).
    /// Использует локальную ФС (для совместимости со старым API).
    /// </summary>
    public static byte[] ReadBytes(string path, int maxBytes)
        => ReadBytes(new RealFileSystem(), path, maxBytes);

    /// <summary>
    /// Читает не более <paramref name="maxBytes"/> первых байтов файла
    /// через указанный провайдер ФС (VFS-01).
    /// </summary>
    public static byte[] ReadBytes(IFileSystem fs, string path, int maxBytes)
    {
        using var stream = fs.OpenRead(path);
        long len = stream.CanSeek ? stream.Length : maxBytes;
        var buffer = new byte[Math.Min(maxBytes, len)];
        ReadFull(stream, buffer, 0, buffer.Length);
        return buffer;
    }

    /// <summary>Размер выборки для определения кодировки/бинарности.</summary>
    private const int SampleSize = 8192;

    /// <summary>Читает строго <paramref name="count"/> байт (или до конца потока).</summary>
    private static void ReadFull(Stream stream, byte[] buffer, int offset, int count)
    {
        int read = 0;
        while (read < count)
        {
            int n = stream.Read(buffer, offset + read, count - read);
            if (n == 0) break;
            read += n;
        }
    }
}