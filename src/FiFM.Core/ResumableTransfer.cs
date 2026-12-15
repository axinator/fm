namespace FiFM.Core;

/// <summary>
/// Докачка прерванных передач (OPS-07): частичная загрузка/выгрузка с offset.
/// Позволяет продолжить передачу с места обрыва, не начиная заново.
/// </summary>
/// <remarks>
/// Для локальных файлов и сетевых провайдеров, поддерживающих Range-запросы,
/// реализован ResumableTransfer с ReadChunk/WriteChunk и атомарной записью.
/// </remarks>
public sealed class ResumableTransfer : IDisposable
{
    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly Stream _stream;
    private long _offset;
    private bool _disposed;

    /// <summary>Создаёт transfer для чтения с возможностью докачки.</summary>
    /// <param name="fs">Файловая система.</param>
    /// <param name="path">Путь к файлу.</param>
    /// <param name="offset">Начальный offset (по умолчанию 0).</param>
    public ResumableTransfer(IFileSystem fs, string path, long offset = 0)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _path = path ?? throw new ArgumentNullException(nameof(path));
        _offset = offset;

        if (!_fs.Exists(path))
            throw new FileNotFoundException($"Файл не найден: {path}");

        _stream = _fs.OpenRead(path);
        if (offset > 0)
            _stream.Seek(offset, SeekOrigin.Begin);
    }

    /// <summary>Общий размер файла (для прогресса).</summary>
    public long TotalSize => _stream.Length;

    /// <summary>Текущий offset (сколько уже передано).</summary>
    public long Offset => _offset;

    /// <summary>Читает следующий блок данных (до size байт).</summary>
    /// <returns>Количество прочитанных байт; 0 — конец файла.</returns>
    public int ReadChunk(byte[] buffer, int size)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer is null) throw new ArgumentNullException(nameof(buffer));
        if (size <= 0) throw new ArgumentOutOfRangeException(nameof(size));

        var read = _stream.Read(buffer, 0, Math.Min(size, buffer.Length));
        _offset += read;
        return read;
    }

    /// <summary>Пропускает блок (для перемещения offset без чтения).</summary>
    public void Skip(long bytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (bytes < 0) throw new ArgumentOutOfRangeException(nameof(bytes));

        _stream.Seek(bytes, SeekOrigin.Current);
        _offset += bytes;
    }

    /// <summary>Освобождает ресурсы.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _stream.Dispose();
    }
}

/// <summary>
/// Запись с поддержкой докачки: буферизует данные и атомарно дозаписывает в конец файла.
/// </summary>
public sealed class ResumableWriter : IDisposable
{
    private readonly IFileSystem _fs;
    private readonly string _path;
    private readonly MemoryStream _buffer = new();
    private bool _disposed;

    /// <summary>Создаёт writer для дозаписи в конец файла.</summary>
    public ResumableWriter(IFileSystem fs, string path)
    {
        _fs = fs ?? throw new ArgumentNullException(nameof(fs));
        _path = path ?? throw new ArgumentNullException(nameof(path));
    }

    /// <summary>Текущий размер буфера (сколько уже записано).</summary>
    public long BufferedBytes => _buffer.Length;

    /// <summary>Добавляет данные в буфер.</summary>
    public void Write(byte[] data, int offset, int count)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (data is null) throw new ArgumentNullException(nameof(data));
        if (offset < 0 || count < 0 || offset + count > data.Length)
            throw new ArgumentOutOfRangeException(nameof(count));

        _buffer.Write(data, offset, count);
    }

    /// <summary>Добавляет строку (UTF-8).</summary>
    public void WriteLine(string text)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text + Environment.NewLine);
        _buffer.Write(bytes, 0, bytes.Length);
    }

    /// <summary>
    /// Финализирует передачу: дозаписывает буфер в файл (атомарно через временный файл).
    /// </summary>
    public void Complete()
    {
        if (_disposed) return; // повторный Complete безопасен
        _disposed = true;
        _buffer.Position = 0;

        // Читаем существующее содержимое и конкатенируем
        var existing = _fs.Exists(_path) ? _fs.ReadAllBytes(_path) : [];
        var newContent = new byte[existing.Length + _buffer.Length];
        Buffer.BlockCopy(existing, 0, newContent, 0, existing.Length);
        Buffer.BlockCopy(_buffer.GetBuffer(), 0, newContent, existing.Length, (int)_buffer.Length);

        // Атомарная замена
        var tempPath = _path + ".tmp";
        try
        {
            _fs.WriteAllBytes(tempPath, newContent);
            if (_fs.Exists(_path)) _fs.DeleteFile(_path);
            _fs.Move(tempPath, _path);
        }
        catch
        {
            if (_fs.Exists(tempPath)) _fs.DeleteFile(tempPath);
            throw;
        }
    }

    /// <summary>Отменяет передачу и очищает буфер.</summary>
    public void Cancel()
    {
        _buffer.SetLength(0);
        _buffer.Position = 0;
    }

    /// <summary>Освобождает ресурсы.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _buffer.Dispose();
    }
}