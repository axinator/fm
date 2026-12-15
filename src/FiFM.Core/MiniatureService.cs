namespace FiFM.Core;

/// <summary>
/// Инструменты миниатюр (PNL-15): определение изображений по расширению
/// и чтение размеров PNG из заголовка (без внешнего декодера).
/// </summary>
public static class MiniatureTools
{
    /// <summary>Расширения файлов-изображений, для которых строится миниатюра.</summary>
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".ico", ".svg", ".tiff",
    };

    /// <summary>Является ли файл изображением (по расширению).</summary>
    public static bool IsImage(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        return ImageExtensions.Contains(System.IO.Path.GetExtension(name));
    }

    /// <summary>
    /// Читает ширину и высоту из заголовка PNG (IHDR, big-endian).
    /// Возвращает false, если данные не PNG или заголовок не читается.
    /// </summary>
    public static bool TryGetPngSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        // PNG: 8 байт сигнатуры + 4 длина + 4 «IHDR» + 4 ширина + 4 высота
        if (data.Length < 24) return false;
        ReadOnlySpan<byte> signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!data[..8].SequenceEqual(signature)) return false;
        if (data[12] != (byte)'I' || data[13] != (byte)'H' || data[14] != (byte)'D' || data[15] != (byte)'R')
            return false;
        width = ReadBigEndianInt32(data[16..]);
        height = ReadBigEndianInt32(data[20..]);
        return width > 0 && height > 0;
    }

    private static int ReadBigEndianInt32(ReadOnlySpan<byte> source) =>
        (source[0] << 24) | (source[1] << 16) | (source[2] << 8) | source[3];
}

/// <summary>
/// Кэш миниатюр (PNL-15): LRU-кэш байтов миниатюр с инвалидацией по дате
/// изменения исходного файла. Значение считается устаревшим, если дата
/// изменения источника изменилась с момента кэширования.
/// </summary>
public sealed class MiniatureCache
{
    /// <summary>Максимум записей в кэше (по умолчанию 128).</summary>
    public int MaxEntries { get; }

    private readonly Dictionary<string, CacheItem> _items = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();

    private sealed record CacheItem(byte[] Data, DateTime Modified);

    /// <summary>Создаёт кэш с указанным пределом записей.</summary>
    public MiniatureCache(int maxEntries = 128)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        MaxEntries = maxEntries;
    }

    /// <summary>Число записей в кэше.</summary>
    public int Count => _items.Count;

    /// <summary>Возвращает байты миниатюры, если они актуальны, иначе null.</summary>
    public byte[]? TryGet(string path, DateTime sourceModified)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!_items.TryGetValue(path, out var item)) return null;
        // Устарела — источник изменён после кэширования
        if (item.Modified != sourceModified)
        {
            Invalidate(path);
            return null;
        }
        // Освежаем позицию в LRU
        _order.Remove(path);
        _order.AddFirst(path);
        return item.Data;
    }

    /// <summary>Кладёт миниатюру в кэш; при переполнении вытесняется неиспользуемая дольше всех.</summary>
    public void Set(string path, byte[] data, DateTime sourceModified)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(data);
        if (_items.ContainsKey(path))
        {
            _order.Remove(path);
            _items.Remove(path);
        }
        else if (_items.Count >= MaxEntries)
        {
            var oldest = _order.Last!.Value;
            _order.RemoveLast();
            _items.Remove(oldest);
        }
        _items[path] = new CacheItem(data, sourceModified);
        _order.AddFirst(path);
    }

    /// <summary>Удаляет запись кэша; возвращает признак удаления.</summary>
    public bool Invalidate(string path)
    {
        if (!_items.Remove(path)) return false;
        _order.Remove(path);
        return true;
    }
}