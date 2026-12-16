using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Иконки строк панелей (UI-02): настоящие иконки исполняемых файлов
/// из Windows (WinIconExtractor) с кэшем по «путь + дата изменения + размер»
/// и глифы по типу файла как фолбэк (на не-Windows или без иконки).
/// </summary>
internal static class IconService
{
    // 32 px: строки показывают 16 px, запас на масштабирование HiDPI
    private const int IconSize = 32;

    // Простой кэш: при переполнении сбрасывается целиком
    // (строки панелей редко содержат более сотни exe-файлов)
    private const int CacheLimit = 1024;

    // Ключ — путь; значение — маркер файла (время изменения, размер) и картинка
    private static readonly Dictionary<string, (long Ticks, long Size, IImage? Icon)> Cache = new();

    /// <summary>
    /// Возвращает настоящую иконку исполняемого файла или null:
    /// не-Windows, не исполняемый тип, нет иконки в оболочке или ошибка.
    /// </summary>
    public static IImage? TryGetRealIcon(FileEntry entry)
    {
        if (entry.IsDirectory || entry.IsParent) return null;
        if (!OperatingSystem.IsWindows()) return null;
        if (FileIconResolver.Resolve(entry) != IconCategory.Executable) return null;

        // Кэш валиден, пока файл не менялся (сравнение по дате и размеру)
        lock (Cache)
        {
            if (Cache.TryGetValue(entry.FullPath, out var cached)
                && cached.Ticks == entry.Modified.Ticks
                && cached.Size == entry.Size)
                return cached.Icon;
        }

        IImage? icon = null;
        try
        {
            var extracted = WinIconExtractor.TryExtract(entry.FullPath, IconSize);
            if (extracted is { } ex) icon = ToImage(ex);
        }
        catch (Exception)
        {
            icon = null; // оболочка может «странным» файлам — не роняем панель
        }

        lock (Cache)
        {
            if (Cache.Count >= CacheLimit) Cache.Clear();
            Cache[entry.FullPath] = (entry.Modified.Ticks, entry.Size, icon);
        }
        return icon;
    }

    /// <summary>Конвертирует буфер BGRA сверху вниз в Avalonia-изображение.</summary>
    /// <remarks>Вызывается только под ОС-гейтом Windows в TryGetRealIcon.</remarks>
    [SupportedOSPlatform("windows")]
    private static IImage ToImage(WinIconExtractor.ExtractedIcon icon)
    {
        var bitmap = new WriteableBitmap(
            new PixelSize(icon.Width, icon.Height),
            new Vector(96, 96),
            PixelFormat.Bgra8888, // буфер GDI DIB — байты B,G,R,A в памяти
            AlphaFormat.Premul);
        // Avalonia 12: запись пикселей через заблокированный фреймбуфер
        using var fb = bitmap.Lock();
        var rowBytes = icon.Width * 4;
        if (fb.RowBytes == rowBytes)
        {
            // Плотная packing: одна копия всего буфера
            Marshal.Copy(icon.PixelsBgra, 0, fb.Address, icon.PixelsBgra.Length);
        }
        else
        {
            // С учётом выравнивания строк — построчно
            for (int y = 0; y < icon.Height; y++)
                Marshal.Copy(icon.PixelsBgra, y * rowBytes,
                    fb.Address + y * fb.RowBytes, rowBytes);
        }
        return bitmap;
    }
}