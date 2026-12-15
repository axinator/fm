using System.IO.Compression;
using System.Text;
using FiFM.Core.Archives;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты <see cref="ArchiveNameCodec"/> и кодировок имён ZIP (ARC-08).</summary>
public sealed class ArchiveNameCodecTests
{
    static ArchiveNameCodecTests()
    {
        // CP866/CP1251: регистрируем провайдер кодовых страниц до первых вызовов
        Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
    }
    [Fact]
    public void Decode_ValidUtf8_ReturnsUtf8()
    {
        var bytes = Encoding.UTF8.GetBytes("Привет.txt");
        Assert.Equal("Привет.txt", ArchiveNameCodec.Decode(bytes));
    }

    [Fact]
    public void Decode_NonUtf8_FallsBackToCp866()
    {
        // «Привет» в CP866 — некорректный UTF-8
        var cp866 = Encoding.GetEncoding(866).GetBytes("Привет.txt");
        Assert.Equal("Привет.txt", ArchiveNameCodec.Decode(cp866));
    }

    [Fact]
    public void Decode_NonUtf8_ExplicitFallback1251()
    {
        var cp1251 = Encoding.GetEncoding(1251).GetBytes("Отчёт.docx");
        Assert.Equal("Отчёт.docx", ArchiveNameCodec.Decode(cp1251, Encoding.GetEncoding(1251)));
    }

    [Fact]
    public void Decode_Ascii_Unchanged()
    {
        Assert.Equal("file.txt", ArchiveNameCodec.Decode(Encoding.ASCII.GetBytes("file.txt")));
    }

    [Fact]
    public void EncodeUtf8_RoundTrip()
    {
        var bytes = ArchiveNameCodec.EncodeUtf8("файл №3.zip");
        Assert.Equal("файл №3.zip", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void TryRepair_Mojibake1251_Repaired()
    {
        // «Отчёт» в CP1251, прочитанное как Latin-1 — классические кракозябры
        var original = "Отчёт.docx";
        var cp1251Bytes = Encoding.GetEncoding(1251).GetBytes(original);
        var mojibake = Encoding.Latin1.GetString(cp1251Bytes);

        var repaired = ArchiveNameCodec.TryRepairMojibake(mojibake);
        Assert.Equal(original, repaired);
    }

    [Fact]
    public void TryRepair_AsciiName_ReturnsNull()
    {
        Assert.Null(ArchiveNameCodec.TryRepairMojibake("normal-file.txt"));
    }

    [Fact]
    public void TryRepair_Empty_ReturnsNull()
    {
        Assert.Null(ArchiveNameCodec.TryRepairMojibake(""));
        Assert.Null(ArchiveNameCodec.TryRepairMojibake(null!));
    }

    [Fact]
    public void TryRepair_HighLatinButNotCyrillic_StillReturnsCandidateOrNull()
    {
        // Случайные high-latin байты могут дать правдоподобный кандидат —
        // проверяем, что результат не пуст и не содержит replacement-символов
        var weird = Encoding.Latin1.GetString(new byte[] { 0x8F, 0xA0, 0xAB });
        var repaired = ArchiveNameCodec.TryRepairMojibake(weird);
        if (repaired is not null)
            Assert.DoesNotContain('\uFFFD', repaired);
    }

    [Fact]
    public void ZipProvider_EntryNameEncoding_LegacyZip_Readable()
    {
        // Собираем ZIP вручную: имя записи в CP866 без флага UTF-8 (бит 11 = 0)
        var dir = Path.Combine(Path.GetTempPath(), "fifm-arc08-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var zipPath = Path.Combine(dir, "legacy.zip");
            var nameBytes = Encoding.GetEncoding(866).GetBytes("Отчёт.txt");
            var contentBytes = Encoding.UTF8.GetBytes("данные");

            WriteLegacyZipEntry(zipPath, nameBytes, contentBytes);

            var provider = new ZipArchiveProvider { EntryNameEncoding = Encoding.GetEncoding(866) };
            var entries = provider.List(zipPath);
            var entry = Assert.Single(entries);
            Assert.Equal("Отчёт.txt", entry.Name);

            using var stream = provider.OpenEntry(zipPath, entry.Name);
            var content = new StreamReader(stream, Encoding.UTF8).ReadToEnd();
            Assert.Equal("данные", content);
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* ignore */ }
        }
    }

    /// <summary>Минимальный ZIP (store, без сжатия) с имяью в заданных байтах.</summary>
    private static void WriteLegacyZipEntry(string zipPath, byte[] nameBytes, byte[] content)
    {
        using var fs = File.Create(zipPath);
        using var zip = new BinaryWriter(fs);

        uint crc = Crc32(content);

        // Местный заголовок (签名 0x04034b50), флаг UTF-8 не ставим
        zip.Write(0x04034b50u);
        zip.Write((ushort)20);   // версия
        zip.Write((ushort)0);    // флаг: нет UTF-8, нет сжатия
        zip.Write((ushort)0);    // метод store
        zip.Write((ushort)0);    // время
        zip.Write((ushort)(DateToDos())); // дата
        zip.Write(crc);
        zip.Write((uint)content.Length);
        zip.Write((uint)content.Length);
        zip.Write((ushort)nameBytes.Length);
        zip.Write((ushort)0);    // длина комментария
        zip.Write(nameBytes);
        zip.Write(content);

        long centralOffset = fs.Position;

        // Центральная директория (签名 0x02014b50)
        zip.Write(0x02014b50u);
        zip.Write((ushort)20);   // версия создания
        zip.Write((ushort)20);   // версия извлечения
        zip.Write((ushort)0);    // флаг
        zip.Write((ushort)0);    // метод
        zip.Write((ushort)0);    // время
        zip.Write((ushort)(DateToDos()));
        zip.Write(crc);
        zip.Write((uint)content.Length);
        zip.Write((uint)content.Length);
        zip.Write((ushort)nameBytes.Length);
        zip.Write((ushort)0);    // длина доп. поля
        zip.Write((ushort)0);    // длина комментария
        zip.Write((ushort)0);    // номер диска
        zip.Write((ushort)0);    // внутренние атрибуты
        zip.Write((uint)0);      // внешние атрибуты
        zip.Write((uint)0);      // смест. местного заголовка
        zip.Write(nameBytes);

        long centralSize = fs.Position - centralOffset;

        // EOCD (签名 0x06054b50)
        zip.Write(0x06054b50u);
        zip.Write((ushort)0); zip.Write((ushort)0);
        zip.Write((ushort)1); zip.Write((ushort)1);
        zip.Write((uint)centralSize);
        zip.Write((uint)centralOffset);
        zip.Write((ushort)0);
    }

    private static int DateToDos()
    {
        var d = DateTime.Now;
        return ((d.Year - 1980) << 9) | (d.Month << 5) | d.Day;
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}