using System.Text;

namespace FiFM.Core;

/// <summary>
/// VIEW-07 (этап 23): постраничное чтение больших файлов для текстовой
/// вкладки просмотрщика — последовательное чтение страницами с ограниченной
/// памятью. Остаток многобайтового символа, разорванного границей страницы,
/// переносится на следующую страницу, поэтому «швы» текста не портятся.
/// Кодировка и бинарность определяются по первой выборке (как в
/// <see cref="ChunkedTextReader"/>).
/// </summary>
public sealed class PagedTextSource : IDisposable
{
    /// <summary>Размер страницы чтения (байт).</summary>
    public const int PageSize = 256 * 1024;

    /// <summary>Размер выборки для определения кодировки/бинарности.</summary>
    private const int SampleSize = 8192;

    private readonly Stream _stream;
    private readonly Encoding _encoding;
    private byte[] _leftover = []; // остаток незавершённого символа предыдущей страницы

    /// <summary>Полный размер файла (байт).</summary>
    public long FileSize { get; }

    /// <summary>Файл похож на бинарный.</summary>
    public bool IsBinary { get; }

    /// <summary>У файла есть BOM.</summary>
    public bool HasBom { get; }

    /// <summary>Кодировка файла.</summary>
    public Encoding Encoding => _encoding;

    /// <summary>Сколько байт прочитано (с учётом остатка).</summary>
    public long ReadBytes { get; private set; }

    /// <summary>Есть ли непрочитанная часть файла.</summary>
    public bool HasMore => ReadBytes < FileSize;

    /// <summary>Открывает источник для последовательного чтения страницами.</summary>
    public PagedTextSource(IFileSystem fs, string path)
    {
        _stream = fs.OpenRead(path);
        var info = fs.GetFileInfo(path);
        FileSize = info?.Size ?? (_stream.CanSeek ? _stream.Length : 0);

        // Выборка для определения кодировки/бинарности (как ChunkedTextReader)
        var sample = new byte[Math.Min(SampleSize, Math.Max(FileSize, 1))];
        var sampleLen = ReadFull(_stream, sample);
        _encoding = EncodingDetector.Detect(sample);
        IsBinary = BinaryDetector.IsBinary(sample);
        HasBom = EncodingDetector.HasBom(sample);
        _stream.Seek(0, SeekOrigin.Begin);
        ReadBytes = 0;
    }

    /// <summary>
    /// Читает следующую страницу текста: до <see cref="PageSize"/> байт (или
    /// до конца файла), декодирует с учётом остатка предыдущей страницы.
    /// В конце файла возвращает пустую строку.
    /// </summary>
    public string ReadNextPage()
    {
        if (!HasMore) return string.Empty;

        var buffer = new byte[PageSize];
        var n = ReadFull(_stream, buffer);
        if (n == 0) return string.Empty;

        // Остаток предыдущей страницы + новые байты — единый массив
        byte[] combined;
        if (_leftover.Length > 0)
        {
            combined = new byte[_leftover.Length + n];
            _leftover.CopyTo(combined, 0);
            buffer.AsSpan(0, n).CopyTo(combined.AsSpan(_leftover.Length));
        }
        else
        {
            combined = buffer.AsSpan(0, n).ToArray();
        }
        ReadBytes += n;

        string text;
        if (!HasMore)
        {
            // Конец файла: декодируем всё, остатков нет
            text = _encoding.GetString(combined);
            _leftover = [];
        }
        else
        {
            // Разделяем последний незавершённый символ: он уйдёт на следующую страницу
            var (complete, tail) = SplitLastIncomplete(combined);
            text = _encoding.GetString(complete);
            _leftover = tail;
        }

        // BOM в начале файла не включаем в текст
        if (ReadBytes - n == 0 && text.Length > 0 && text[0] == '\uFEFF')
            text = text.Substring(1);
        return text;
    }

    /// <summary>Закрывает поток источника.</summary>
    public void Dispose() => _stream.Dispose();

    /// <summary>Читает строго <paramref name="count"/> байт (или до конца потока).</summary>
    private static int ReadFull(Stream stream, byte[] buffer)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }
        return read;
    }

    /// <summary>
    /// Отделяет последний незавершённый UTF-8 символ от конца массива
    /// (для однобайтовых кодировок символы не разрываются). Возвращает
    /// полную часть и хвост-остаток.
    /// </summary>
    private (byte[] Complete, byte[] Tail) SplitLastIncomplete(byte[] data)
    {
        // UTF-8: единственный поддерживаемый здесь переменный многобайтовый формат
        if (_encoding.CodePage != 65001)
            return (data, []);

        // Хвост: непрерывные продолжения 10xxxxxx
        var end = data.Length;
        var start = end - 1;
        while (start >= 0 && (data[start] & 0xC0) == 0x80) start--;
        if (start < 0) return (data, []); // только продолжения — повреждение, отдаём всё

        var lead = data[start];
        var expected = lead >= 0xF0 ? 4 : lead >= 0xE0 ? 3 : lead >= 0xC0 ? 2 : 1;
        var available = end - start;
        return available >= expected
            ? (data, [])                      // последний символ цел
            : (data[..start], data[start..]); // символ разорван — переносим на след. страницу
    }
}