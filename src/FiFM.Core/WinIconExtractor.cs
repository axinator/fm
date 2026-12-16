using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace FiFM.Core;

/// <summary>
/// Извлечение настоящих иконок исполняемых файлов Windows (UI-02).
/// P/Invoke к shell32/user32/gdi32: получаем HICON файла, конвертируем в
/// буфер BGRA сверху вниз для отображения в Avalonia. Все сбои молча
/// проглатываются (возвращаем null) — UI фолбэчит на глиф по типу.
/// </summary>
[SupportedOSPlatform("windows")]
public static class WinIconExtractor
{
    /// <summary>Результат: ширина, высота и пиксельный буфер BGRA (сверху вниз).</summary>
    /// <param name="Width">Ширина иконки в пикселях.</param>
    /// <param name="Height">Высота иконки в пикселях.</param>
    /// <param name="PixelsBgra">Буфер пикселей длины Width*Height*4 (байты B,G,R,A).</param>
    public sealed record ExtractedIcon(int Width, int Height, byte[] PixelsBgra);

    /// <summary>
    /// Извлекает иконку файла (для exe — иконка, вложенная в ресурс файла).
    /// Возвращает null, если файл недоступен, API недоступен или сбой при конвертации.
    /// </summary>
    /// <param name="filePath">Полный путь к файлу.</param>
    /// <param name="size">Желаемый размер стороны иконки в пикселях (система может дать свой).</param>
    public static ExtractedIcon? TryExtract(string filePath, int size = 32)
    {
        if (size <= 0 || string.IsNullOrEmpty(filePath)) return null;
        // Явный ОС-гейт: на Linux/macOS нет shell32 — сразу фолбэк-глиф в UI
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            // 1) Основной путь: SHGetFileInfoW (документированный API, работает всегда)
            var hIcon = GetFileIconShGetFileInfo(filePath);

            // 2) Фолбэк: PrivateExtractIconsW (недокументированный; на части систем
            //    экспорт отсутствует — DllImport бросит, ловим и идём дальше)
            if (hIcon == IntPtr.Zero)
                hIcon = TryPrivateExtractIcon(filePath, size);
            if (hIcon == IntPtr.Zero) return null;

            try
            {
                // 3) HICON -> два GDI-битмапа (маска + цвет), выбираем цветной
                if (!GetIconInfo(hIcon, out var info)) return null;
                try
                {
                    var bmp = info.HbmColor != IntPtr.Zero ? info.HbmColor : info.HbmMask;
                    if (bmp == IntPtr.Zero) return null;

                    // Фактический размер битмапа (система может дать не 32×32)
                    if (!TryGetBitmapSize(bmp, out var bmiW, out var bmiH)) return null;
                    if (bmiW <= 0 || bmiH <= 0) return null;

                    // 4) Битмап -> BGRA-буфер. GetDIBits требует HDC: создаём
                    //    совместимый DC и выбираем в него битмап (прямой вызов
                    //    с NULL-DC падает с ошибкой 87).
                    var pixels = BitmapToBgra(bmp, bmiW, bmiH);
                    return pixels is null ? null : new ExtractedIcon(bmiW, bmiH, pixels);
                }
                finally
                {
                    // Освобождаем GDI-ресурсы GetIconInfo
                    if (info.HbmMask != IntPtr.Zero) DeleteObject(info.HbmMask);
                    if (info.HbmColor != IntPtr.Zero) DeleteObject(info.HbmColor);
                }
            }
            finally
            {
                DestroyIcon(hIcon);
            }
        }
        catch
        {
            // Любая ошибка P/Invoke — фолбэк-глиф по типу файла
            return null;
        }
    }

    /// <summary>Иконка через SHGetFileInfoW (SHGFI_ICON | SHGFI_LARGEICON).</summary>
    private static IntPtr GetFileIconShGetFileInfo(string path)
    {
        var info = new ShFileInfo();
        var result = SHGetFileInfoW(path, 0, ref info, (uint)Marshal.SizeOf<ShFileInfo>(),
            SHGFI_ICON | SHGFI_LARGEICON);
        return result == IntPtr.Zero ? IntPtr.Zero : info.HIcon;
    }

    /// <summary>Иконка через PrivateExtractIconsW; null при любой ошибке.</summary>
    private static IntPtr TryPrivateExtractIcon(string path, int size)
    {
        try
        {
            var icons = new IntPtr[1];
            var count = PrivateExtractIconsW(path, 0, size, size, icons, out var filled, 0);
            return count > 0 && filled > 0 ? icons[0] : IntPtr.Zero;
        }
        catch
        {
            return IntPtr.Zero; // экспорт может отсутствовать в системе
        }
    }

    /// <summary>
    /// Конвертирует GDI-битмап 32bpp в буфер BGRA (top-down DIB).
    /// Возвращает null при сбое GetDIBits.
    /// </summary>
    private static byte[]? BitmapToBgra(IntPtr bitmap, int width, int height)
    {
        var hdc = CreateCompatibleDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return null;
        try
        {
            var previous = SelectObject(hdc, bitmap);
            try
            {
                var header = new BmiHeader
                {
                    BiSize = Marshal.SizeOf<BmiHeader>(),
                    BiWidth = width,
                    BiHeight = -height, // отрицательная высота — top-down порядок строк
                    BiPlanes = 1,
                    BiBitCount = 32,
                };
                var buffer = Marshal.AllocHGlobal(width * height * 4);
                try
                {
                    var rows = GetDIBits(hdc, bitmap, 0, (uint)height, buffer, ref header, DibRgb);
                    if (rows <= 0) return null;
                    var pixels = new byte[width * height * 4];
                    Marshal.Copy(buffer, pixels, 0, pixels.Length);
                    return pixels;
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            finally
            {
                SelectObject(hdc, previous);
            }
        }
        finally
        {
            DeleteDC(hdc);
        }
    }

    /// <summary>Читает реальные размеры GDI-битмапа через GetObject.</summary>
    private static bool TryGetBitmapSize(IntPtr bitmap, out int width, out int height)
    {
        width = height = 0;
        var bmi = new NativeBitmap();
        var filled = GetObject(bitmap, Marshal.SizeOf<NativeBitmap>(), ref bmi);
        if (filled == 0) return false;
        width = bmi.BmWidth;
        height = bmi.BmHeight;
        return true;
    }

    private const uint SHGFI_ICON = 0x000000100; // запросить HICON
    private const uint SHGFI_LARGEICON = 0x000000000; // большой размер (32×32 обычно)
    private const uint DibRgb = 0; // BI_RGB, без палитры

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr HIcon;
        public IntPtr IIcon;
        public uint DwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string SzDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string SzTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool FIcon;
        public int XHotspot;
        public int YHotspot;
        public IntPtr HbmMask;   // монохромная маска
        public IntPtr HbmColor;  // цветной битмап с альфой
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BmiHeader
    {
        public int BiSize;
        public int BiWidth;
        public int BiHeight;
        [MarshalAs(UnmanagedType.U2)] public short BiPlanes;
        [MarshalAs(UnmanagedType.U2)] public short BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int BmType;
        public int BmWidth;
        public int BmHeight;
        public int BmWidthBytes;
        [MarshalAs(UnmanagedType.U2)] public short BmPlanes;
        [MarshalAs(UnmanagedType.U2)] public short BmBitsPixel;
        public IntPtr BmBits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbSizeInfo, uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIconsW(
        string szFileName, int nIconIndex, int cxIcon, int cyIcon,
        IntPtr[] phicon, out uint pculIcons, uint dwFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out IconInfo piconinfo);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hoobj);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan,
        uint cScanLines, IntPtr lpvBits, ref BmiHeader lpbmi, uint uUsage);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref NativeBitmap pvBuffer);
}