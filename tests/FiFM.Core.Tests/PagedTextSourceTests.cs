using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты VIEW-07: постраничное чтение больших файлов — последовательные
/// страницы, перенос разорванного UTF-8 символа через границу страницы,
/// определение бинарности и BOM, отслеживание прогресса чтения.
/// </summary>
public class PagedTextSourceTests
{
    /// <summary>Создаёт файл в in-memory ФС и возвращает источник.</summary>
    private static (PagedTextSource Source, string Content) CreateSource(string name, string content)
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/data");
        fs.SeedFile("/data/" + name, content);
        return (new PagedTextSource(fs, "/data/" + name), content);
    }

    /// <summary>Малый файл читается одной страницей полностью.</summary>
    [Fact]
    public void SmallFile_ReadsAllInOnePage()
    {
        var (source, content) = CreateSource("small.txt", "привет мир");
        using (source)
        {
            Assert.False(source.IsBinary);
            var text = source.ReadNextPage();
            Assert.Equal(content, text);
            Assert.False(source.HasMore);
            Assert.Equal(source.ReadNextPage(), string.Empty); // после конца — пусто
        }
    }

    /// <summary>Большой файл: последовательные страницы склеиваются в исходный текст.</summary>
    [Fact]
    public void LargeFile_SequentialPages_ReassembleContent()
    {
        // 600 КБ ASCII — три страницы по 256 КБ
        var content = new string('x', 600 * 1024);
        var (source, _) = CreateSource("big.txt", content);
        using (source)
        {
            Assert.True(source.HasMore);
            var sb = new StringBuilder();
            var pages = 0;
            while (source.HasMore)
            {
                sb.Append(source.ReadNextPage());
                pages++;
            }
            Assert.Equal(3, pages);
            Assert.Equal(content, sb.ToString());
            Assert.Equal(source.FileSize, source.ReadBytes);
        }
    }

    /// <summary>UTF-8 символ на границе страницы не портится (остаток переносится).</summary>
    [Fact]
    public void Utf8Character_SplitAtPageBoundary_NotCorrupted()
    {
        // Символ «я» (2 байта UTF-8) начинается на последнем байте первой страницы
        var content = new string('A', PagedTextSource.PageSize - 1) + "я" + new string('B', 10);
        var (source, _) = CreateSource("seam.txt", content);
        using (source)
        {
            var sb = new StringBuilder();
            while (source.HasMore)
                sb.Append(source.ReadNextPage());
            Assert.Equal(content, sb.ToString());
        }
    }

    /// <summary>Бинарный файл распознаётся.</summary>
    [Fact]
    public void BinaryFile_Detected()
    {
        var content = "abc\0\0\0binary";
        var (source, _) = CreateSource("bin.dat", content);
        using (source)
        {
            Assert.True(source.IsBinary);
        }
    }

    /// <summary>BOM не попадает в текст первой страницы.</summary>
    [Fact]
    public void Bom_Stripped()
    {
        var (source, _) = CreateSource("bom.txt", "\uFEFFhello");
        using (source)
        {
            Assert.True(source.HasBom);
            var text = source.ReadNextPage();
            Assert.Equal("hello", text);
        }
    }

    /// <summary>Кодировка определяется по выборке (UTF-8 текст).</summary>
    [Fact]
    public void Encoding_Detected_ForUtf8()
    {
        var (source, _) = CreateSource("utf8.txt", "текст в UTF-8");
        using (source)
        {
            Assert.Equal(65001, source.Encoding.CodePage);
        }
    }

    /// <summary>HasMore/ReadBytes отражают прогресс чтения.</summary>
    [Fact]
    public void Progress_ReflectsReadBytes()
    {
        var content = new string('y', 300 * 1024);
        var (source, _) = CreateSource("prog.txt", content);
        using (source)
        {
            Assert.Equal(content.Length, source.FileSize); // ASCII: байт == символ
            Assert.True(source.HasMore);
            source.ReadNextPage(); // 256 КБ
            Assert.True(source.HasMore);
            Assert.Equal(PagedTextSource.PageSize, source.ReadBytes);
            source.ReadNextPage(); // остаток
            Assert.False(source.HasMore);
        }
    }
}