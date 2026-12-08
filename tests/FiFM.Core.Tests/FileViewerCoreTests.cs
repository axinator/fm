using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты ядра просмотрщика/редактора: детектор кодировок, определение
/// бинарности, hex-дамп, чанковое чтение и чтение префикса байтов.
/// </summary>
public class FileViewerCoreTests : TempDirFixture
{
    /// <summary>Извлекает ASCII-столбец строки hex-дампа (между «|»).</summary>
    private static string AsciiPart(string line)
    {
        int first = line.IndexOf('|');
        int last = line.LastIndexOf('|');
        return line.Substring(first + 1, last - first - 1);
    }

    // ===================== EncodingDetector =====================

    /// <summary>UTF-8 BOM определяется как UTF-8.</summary>
    [Fact]
    public void Detect_Utf8Bom_ReturnsUtf8()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF, 0x48, 0x69 };
        Assert.Same(Encoding.UTF8, EncodingDetector.Detect(bytes));
    }

    /// <summary>UTF-16 LE BOM определяется как Unicode.</summary>
    [Fact]
    public void Detect_Utf16LeBom_ReturnsUnicode()
    {
        var bytes = new byte[] { 0xFF, 0xFE, 0x48, 0x00 };
        Assert.Same(Encoding.Unicode, EncodingDetector.Detect(bytes));
    }

    /// <summary>UTF-16 BE BOM определяется как BigEndianUnicode.</summary>
    [Fact]
    public void Detect_Utf16BeBom_ReturnsBigEndian()
    {
        var bytes = new byte[] { 0xFE, 0xFF, 0x00, 0x48 };
        Assert.Same(Encoding.BigEndianUnicode, EncodingDetector.Detect(bytes));
    }

    /// <summary>UTF-32 LE BOM отличается от UTF-16 LE и определяется как UTF-32.</summary>
    [Fact]
    public void Detect_Utf32LeBom_ReturnsUtf32()
    {
        var bytes = new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x48, 0x00, 0x00, 0x00 };
        Assert.Same(Encoding.UTF32, EncodingDetector.Detect(bytes));
    }

    /// <summary>Валидный UTF-8 без BOM определяется как UTF-8.</summary>
    [Fact]
    public void Detect_PlainValidUtf8_ReturnsUtf8()
    {
        var bytes = Encoding.UTF8.GetBytes("Привет мир"); // без BOM
        Assert.Same(Encoding.UTF8, EncodingDetector.Detect(bytes));
    }

    /// <summary>Невалидный UTF-8 falls back на ANSI (системная кодировка).</summary>
    [Fact]
    public void Detect_InvalidUtf8_FallsBackToDefault()
    {
        var bytes = new byte[] { 0x48, 0x69, 0xFF, 0xFE }; // 0xFF — невалидный UTF-8
        Assert.Equal(Encoding.Default.BodyName, EncodingDetector.Detect(bytes).BodyName);
    }

    /// <summary>HasBom распознаёт все метки порядка байтов.</summary>
    [Fact]
    public void HasBom_DetectsAllMarks()
    {
        Assert.True(EncodingDetector.HasBom([0xEF, 0xBB, 0xBF, 0x41]));        // UTF-8
        Assert.True(EncodingDetector.HasBom([0xFF, 0xFE, 0x41, 0x00]));        // UTF-16 LE
        Assert.True(EncodingDetector.HasBom([0xFE, 0xFF, 0x00, 0x41]));        // UTF-16 BE
        Assert.False(EncodingDetector.HasBom([0x41, 0x42, 0x43]));             // нет BOM
    }

    // ===================== BinaryDetector =====================

    /// <summary>Обычный текст не считается бинарным.</summary>
    [Fact]
    public void IsBinary_PlainText_ReturnsFalse()
    {
        var bytes = Encoding.UTF8.GetBytes("Это обычный текст\nв две строки.\n");
        Assert.False(BinaryDetector.IsBinary(bytes));
    }

    /// <summary>NUL-байт — достоверный признак бинарного файла.</summary>
    [Fact]
    public void IsBinary_NulByte_ReturnsTrue()
    {
        var bytes = new byte[] { 0x48, 0x65, 0x6C, 0x6C, 0x00, 0x6F };
        Assert.True(BinaryDetector.IsBinary(bytes));
    }

    /// <summary>Высокая доля управляющих символов — бинарный файл.</summary>
    [Fact]
    public void IsBinary_ManyControlChars_ReturnsTrue()
    {
        var bytes = new byte[1000];
        Array.Fill(bytes, (byte)0x01); // управляющий символ
        Assert.True(BinaryDetector.IsBinary(bytes));
    }

    // ===================== HexDump =====================

    /// <summary>Формат дампа: смещение + hex + ASCII-столбец.</summary>
    [Fact]
    public void HexDump_Hello_Format()
    {
        var lines = HexDump.Format(Encoding.ASCII.GetBytes("Hello"));
        Assert.Single(lines);
        Assert.StartsWith("00000000  ", lines[0]);
        Assert.Contains("48 65 6C 6C 6F", lines[0]);
        Assert.Equal("Hello", AsciiPart(lines[0]).TrimEnd());
    }

    /// <summary>Дамп разбивается на строки по 16 байт со смещениями.</summary>
    [Fact]
    public void HexDump_MultipleLines()
    {
        var lines = HexDump.Format(new byte[40]); // 0, 16, 32
        Assert.Equal(3, lines.Count);
        Assert.StartsWith("00000010", lines[1]);
        Assert.StartsWith("00000020", lines[2]);
    }

    /// <summary>maxBytes ограничивает количество строк дампа.</summary>
    [Fact]
    public void HexDump_MaxBytes_LimitsOutput()
    {
        var lines = HexDump.Format(new byte[100], maxBytes: 32);
        Assert.Equal(2, lines.Count);
    }

    /// <summary>Непечатные символы в ASCII-столбце отображаются точкой.</summary>
    [Fact]
    public void HexDump_NonPrintable_Dot()
    {
        var lines = HexDump.Format(new byte[] { 0x41, 0x00, 0x42 }); // 'A', NUL, 'B'
        Assert.Equal("A.B", AsciiPart(lines[0]).TrimEnd());
    }

    // ===================== ChunkedTextReader =====================

    /// <summary>Малый текстовый файл читается целиком.</summary>
    [Fact]
    public void ChunkedRead_SmallFile_FullText()
    {
        var path = MakeFile("small.txt", "Привет мир");
        var preview = ChunkedTextReader.Read(path);
        Assert.Equal("Привет мир", preview.Text);
        Assert.False(preview.Truncated);
        Assert.False(preview.IsBinary);
    }

    /// <summary>Файл больше лимита обрезается (Truncated=true).</summary>
    [Fact]
    public void ChunkedRead_LargeFile_Truncated()
    {
        var path = MakeFile("big.txt", new string('x', 100_000));
        var preview = ChunkedTextReader.Read(path, maxBytes: 1024);
        Assert.True(preview.Truncated);
        Assert.Equal(1024, preview.Text.Length); // 'x' — 1 байт = 1 символ
    }

    /// <summary>UTF-16 файл с BOM декодируется корректно (BOM отбрасывается).</summary>
    [Fact]
    public void ChunkedRead_Utf16WithBom_DecodesText()
    {
        const string text = "Hello UTF-16";
        var path = Path.Combine(Root, "utf16.txt");
        var bytes = Encoding.Unicode.GetPreamble()
            .Concat(Encoding.Unicode.GetBytes(text)).ToArray();
        File.WriteAllBytes(path, bytes);

        var preview = ChunkedTextReader.Read(path);

        Assert.Equal(text, preview.Text);
        Assert.Same(Encoding.Unicode, preview.Encoding);
    }

    /// <summary>Бинарный файл распознаётся (IsBinary=true).</summary>
    [Fact]
    public void ChunkedRead_BinaryFile_DetectedAsBinary()
    {
        var path = Path.Combine(Root, "bin.dat");
        var bytes = new byte[100];
        Array.Fill(bytes, (byte)0x41);
        bytes[0] = 0x00; // NUL → бинарный
        File.WriteAllBytes(path, bytes);

        var preview = ChunkedTextReader.Read(path);

        Assert.True(preview.IsBinary);
    }

    /// <summary>Большой логический объём ограничен лимитом чтения.</summary>
    [Fact]
    public void ChunkedRead_HugeLogicalContent_StaysBounded()
    {
        // 5000 строк ≈ 50 КБ; читаем только первые 16 КБ → файл обрезается
        var path = MakeFile("big.txt", string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"line {i}")));
        var preview = ChunkedTextReader.Read(path, maxBytes: 16 * 1024);
        Assert.True(preview.Truncated);
        Assert.True(preview.Text.Length <= 16 * 1024);
    }

    // ===================== ChunkedTextReader.ReadBytes =====================

    /// <summary>ReadBytes возвращает только префикс заданной длины.</summary>
    [Fact]
    public void ReadBytes_ReturnsPrefixOnly()
    {
        var path = MakeFile("bin.dat", new string('x', 1000));
        var bytes = ChunkedTextReader.ReadBytes(path, 64);
        Assert.Equal(64, bytes.Length);
    }

    /// <summary>ReadBytes для малого файла возвращает его целиком.</summary>
    [Fact]
    public void ReadBytes_SmallFile_ReturnsWholeFile()
    {
        var path = MakeFile("small.dat", "abc");
        var bytes = ChunkedTextReader.ReadBytes(path, 1024);
        Assert.Equal(3, bytes.Length);
    }

    // ===================== ChunkedTextReader через IFileSystem (VFS-01) =====================

    [Fact]
    public void Read_ЧерезInMemory_ДекодируетТекст()
    {
        // VFS-01: просмотрщик работает через IFileSystem без прямых System.IO.
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/docs");
        fs.WriteAllText("/docs/note.txt", "привет");

        var preview = ChunkedTextReader.Read(fs, "/docs/note.txt");

        Assert.Equal("привет", preview.Text);
        Assert.False(preview.Truncated);
        Assert.False(preview.IsBinary);
    }

    [Fact]
    public void Read_ЧерезInMemory_ОбрезкаПриПревышенииЛимита()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/big.txt", new string('A', 500));

        var preview = ChunkedTextReader.Read(fs, "/big.txt", maxBytes: 100);

        Assert.Equal(100, preview.Text.Length);
        Assert.True(preview.Truncated);
    }

    [Fact]
    public void ReadBytes_ЧерезInMemory_Ограничение()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllBytes("/blob.bin", Enumerable.Range(1, 300).Select(i => (byte)i).ToArray());

        var bytes = ChunkedTextReader.ReadBytes(fs, "/blob.bin", 64);

        Assert.Equal(64, bytes.Length);
        Assert.Equal(1, bytes[0]);
    }
}