using System.IO.Compression;
using FiFM.Core.Archives;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// VFS-06: вложенные архивы и лимиты — детекция формата по сигнатуре,
/// листинг и чтение записей внутри вложенных архивов, лимит глубины.
/// </summary>
public sealed class NestedArchiveTests : IDisposable
{
    private readonly string _temp =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fifm-nested-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_temp))
            System.IO.Directory.Delete(_temp, recursive: true);
    }

    private string TempFile(string name) => System.IO.Path.Combine(_temp, name);

    private string Prepare()
    {
        System.IO.Directory.CreateDirectory(_temp);
        return _temp;
    }

    private static byte[] BuildZip(params (string Name, string Content)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in entries)
            {
                var entry = archive.CreateEntry(name);
                using var writer = new StreamWriter(entry.Open());
                writer.Write(content);
            }
        }

        return memory.ToArray();
    }

    private static byte[] BuildZipContainingZip(byte[] innerZipContent)
    {
        // внешний zip с вложенным zip-файлом внутри (бинарные байты напрямую)
        using var result = new MemoryStream();
        using (var archive = new ZipArchive(result, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("inner.zip");
            using var stream = entry.Open();
            stream.Write(innerZipContent);
        }

        return result.ToArray();
    }

    // --- детекция формата ---

    [Fact]
    public void DetectFormat_ZipMagic_Recognised()
    {
        var zip = new MemoryStream(BuildZip(("a.txt", "data")));
        Assert.Equal(NestedArchiveFormat.Zip, NestedArchives.DetectFormat(zip));
    }

    [Fact]
    public void DetectFormat_ZipStream_PositionRestored()
    {
        var zip = new MemoryStream(BuildZip(("a.txt", "data")));
        zip.Position = 0;
        _ = NestedArchives.DetectFormat(zip);
        Assert.Equal(0, zip.Position); // сигнатурный анализ не сдвигает позицию
    }

    [Fact]
    public void DetectFormat_PlainText_NotArchive()
    {
        var plain = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("обычный текст, не архив"));
        Assert.Null(NestedArchives.DetectFormat(plain));
        Assert.False(NestedArchives.IsArchiveStream(plain));
    }

    [Fact]
    public void DetectFormat_GzipAndTarMagic()
    {
        using var gz = new MemoryStream();
        using (var gzip = new GZipStream(gz, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(System.Text.Encoding.UTF8.GetBytes("данные"));
        }

        gz.Position = 0;
        Assert.Equal(NestedArchiveFormat.Gzip, NestedArchives.DetectFormat(gz));
    }

    // --- листинг вложенного архива ---

    [Fact]
    public void ListNested_ZipInZip_ReturnsInnerEntries()
    {
        Prepare();
        var innerZip = BuildZip(("deep.txt", "глубокое содержимое"), ("dir/inside.txt", "внутри каталога"));
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZipContainingZip(innerZip));

        var service = new ArchiveService();
        Assert.True(service.IsNestedArchive(outer, "inner.zip"));

        var entries = service.ListNested(outer, "inner.zip");
        Assert.Contains(entries, e => e.Name == "deep.txt" && !e.IsDirectory);
        Assert.Contains(entries, e => e.Name.StartsWith("dir", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void IsNestedArchive_PlainEntry_False()
    {
        Prepare();
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZip(("text.txt", "просто текст")));

        var service = new ArchiveService();
        Assert.False(service.IsNestedArchive(outer, "text.txt"));
    }

    [Fact]
    public void ListNested_NonArchiveEntry_ThrowsInvalidData()
    {
        Prepare();
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZip(("text.txt", "не архив")));

        var service = new ArchiveService();
        Assert.Throws<InvalidDataException>(() => service.ListNested(outer, "text.txt"));
    }

    // --- рекурсивное чтение ---

    [Fact]
    public void ReadNestedEntry_TwoLevels_ReturnsData()
    {
        Prepare();
        var innerZip = BuildZip(("folder/data.txt", "данные второго уровня"));
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZipContainingZip(innerZip));

        var service = new ArchiveService();
        var data = service.ReadNestedEntry(outer, "inner.zip/folder/data.txt");
        Assert.Equal("данные второго уровня", System.Text.Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void ReadNestedEntry_ThroughDirectory_SameResult()
    {
        Prepare();
        var innerZip = BuildZip(("a/b/c.txt", "через каталоги"));
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZipContainingZip(innerZip));

        var service = new ArchiveService();
        var data = service.ReadNestedEntry(outer, "inner.zip/a/b/c.txt");
        Assert.Equal("через каталоги", System.Text.Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void ReadNestedEntry_MissingSegment_ThrowsFileNotFound()
    {
        Prepare();
        var innerZip = BuildZip(("only.txt", "единственный"));
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZipContainingZip(innerZip));

        var service = new ArchiveService();
        Assert.Throws<FileNotFoundException>(
            () => service.ReadNestedEntry(outer, "inner.zip/no-such.txt"));
    }

    [Fact]
    public void ReadNestedEntry_NestedNotArchive_ThrowsInvalidData()
    {
        Prepare();
        // внешний zip → внутренний «псевдо-архив» с правильным именем, но не архив
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZip(
            ("fake.zip", "это не архив, просто текст"),
            ("real.txt", "данные")));

        var service = new ArchiveService();
        Assert.Throws<InvalidDataException>(() => service.ReadNestedEntry(outer, "fake.zip/x.txt"));
    }

    [Fact]
    public void ReadNestedEntry_SingleSegment_ReadsOuterEntry()
    {
        Prepare();
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZip(("top.txt", "верхний уровень")));

        var service = new ArchiveService();
        var data = service.ReadNestedEntry(outer, "top.txt");
        Assert.Equal("верхний уровень", System.Text.Encoding.UTF8.GetString(data));
    }

    [Fact]
    public void ReadNestedEntry_EmptyPath_ThrowsArgumentException()
    {
        Prepare();
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZip(("a.txt", "данные")));

        var service = new ArchiveService();
        Assert.Throws<ArgumentException>(() => service.ReadNestedEntry(outer, ""));
    }

    // --- лимит вложенности ---

    [Fact]
    public void MaxNestingDepth_IsDefined()
    {
        Assert.True(ArchiveService.MaxNestingDepth >= 1);
        Assert.Equal(NestedArchives.MaxDepth, ArchiveService.MaxNestingDepth);
    }

    [Fact]
    public void ListNested_DepthOverLimit_Throws()
    {
        Prepare();
        var outer = TempFile("outer.zip");
        System.IO.File.WriteAllBytes(outer, BuildZip(("a.zip", "x")));

        var service = new ArchiveService();
        // глубина выше лимита — ошибка сразу, до чтения
        Assert.Throws<InvalidOperationException>(
            () => service.ListNested(outer, "a.zip", depth: ArchiveService.MaxNestingDepth + 1));
    }

    // --- вложенный gzip-файл как архив ---

    [Fact]
    public void IsNestedArchive_GzipEntry_Recognised()
    {
        Prepare();
        using var gz = new MemoryStream();
        using (var gzip = new GZipStream(gz, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(System.Text.Encoding.UTF8.GetBytes("сжатое тело"));
        }

        var outer = TempFile("outer2.zip");
        using (var zipOut = new FileStream(outer, FileMode.Create))
        using (var archive = new ZipArchive(zipOut, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("inner.gz");
            using var stream = entry.Open();
            gz.Position = 0;
            gz.CopyTo(stream);
        }

        var service = new ArchiveService();
        Assert.True(service.IsNestedArchive(outer, "inner.gz"));

        // листинг однофайлового gzip: имя — из displayName без .gz
        var entries = service.ListNested(outer, "inner.gz");
        var entry2 = Assert.Single(entries);
        Assert.Equal("inner", entry2.Name);

        // распакованное содержимое gzip читается через внешний провайдер
        var raw = service.ReadEntryBytes(outer, "inner.gz");
        using var gzIn = new GZipStream(new MemoryStream(raw), CompressionMode.Decompress);
        using var text = new StreamReader(gzIn);
        Assert.Equal("сжатое тело", text.ReadToEnd());
    }
}