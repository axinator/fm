using System.Runtime.Versioning;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты извлечения настоящих иконок исполняемых файлов Windows (UI-02).
/// OS-зависимые: на не-Windows тяжёлые проверки пропускаются рантайм-гейтом;
/// аннотация класса снимает CA1416 у вызовов Windows-only API.
/// </summary>
[SupportedOSPlatform("windows")]
public class WinIconExtractorTests
{
    /// <summary>Полный путь к заведомо существующему exe-файлу Windows.</summary>
    private static string KnownExe() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            "notepad.exe");

    [Fact]
    public void TryExtract_NonWindows_ReturnsNull()
    {
        if (OperatingSystem.IsWindows()) return; // на Windows смысл проверки иная
        Assert.Null(WinIconExtractor.TryExtract(KnownExe()));
    }

    [Fact]
    public void TryExtract_MissingFile_ReturnsNull()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(WinIconExtractor.TryExtract(@"C:\нет\такого\файла.exe"));
    }

    [Fact]
    public void TryExtract_EmptyPath_ReturnsNull()
    {
        // Валидация аргументов не зависит от ОС
        Assert.Null(WinIconExtractor.TryExtract(""));
        Assert.Null(WinIconExtractor.TryExtract(null!));
    }

    [Fact]
    public void TryExtract_RealExe_ReturnsSquareBgraBitmap()
    {
        if (!OperatingSystem.IsWindows()) return;
        var exe = KnownExe();
        if (!File.Exists(exe)) return; // нет типичного пути — пропускаем

        var icon = WinIconExtractor.TryExtract(exe, 32);

        Assert.NotNull(icon);
        // Размер даёт система (обычно 32×32, но может отличаться) —
        // проверяем инварианты: квадрат, положительные стороны, длина буфера
        Assert.True(icon!.Width > 0 && icon.Width == icon.Height);
        Assert.Equal(icon.Width * icon.Height * 4, icon.PixelsBgra.Length);
    }

    [Fact]
    public void TryExtract_NotAnIcon_ReturnsNullWithoutThrowing()
    {
        if (!OperatingSystem.IsWindows()) return;
        var tmp = Path.Combine(Path.GetTempPath(), "fifm-not-icon-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            File.WriteAllBytes(tmp, [0x4D, 0x5A, 0x00, 0x01, 0x02, 0x03]); // «MZ» + мусор
            // Не должен бросать исключение: null либо заглушка shell-а
            var icon = WinIconExtractor.TryExtract(tmp);
            Assert.True(icon is null || icon.PixelsBgra.Length > 0);
        }
        finally
        {
            File.Delete(tmp);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void TryExtract_NonPositiveSize_ReturnsNull(int size)
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.Null(WinIconExtractor.TryExtract(KnownExe(), size));
    }
}