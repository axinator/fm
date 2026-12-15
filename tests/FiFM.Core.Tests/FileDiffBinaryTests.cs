using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты бинарного сравнения файлов (DIFF-02).</summary>
public sealed class FileDiffBinaryTests : TempDirFixture
{
    /// <summary>Создаёт файл с указанными байтами без BOM и возвращает путь.</summary>
    private string MakeBytes(string name, byte[] content)
    {
        var path = Path.Combine(Root, name);
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, content);
        return path;
    }

    [Fact]
    public void DiffFilesBinary_IdenticalFiles_ReturnsIdentical()
    {
        var a = MakeBytes("a.bin", Encoding.UTF8.GetBytes("одинаковое содержимое"));
        var b = MakeBytes("b.bin", Encoding.UTF8.GetBytes("одинаковое содержимое"));

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.True(result.Identical);
        Assert.Equal(0, result.Offset);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void DiffFilesBinary_EmptyFiles_Identical()
    {
        var a = MakeBytes("empty1.bin", []);
        var b = MakeBytes("empty2.bin", []);

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.True(result.Identical);
    }

    [Fact]
    public void DiffFilesBinary_DifferentLengths_PrefixCommon_TailDiffers()
    {
        // Короткий файл — строгий префикс длинного: разница в «хвосте».
        var a = MakeBytes("short.bin", Encoding.UTF8.GetBytes("AB"));
        var b = MakeBytes("long.bin", Encoding.UTF8.GetBytes("ABC"));

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.False(result.Identical);
        Assert.Equal(2, result.Offset); // позиция первого расхождения
        Assert.Equal((byte)0, result.LeftByte);  // левый файл закончился
        Assert.Equal((byte)'C', result.RightByte);
    }

    [Fact]
    public void DiffFilesBinary_FirstDifference_PosAndBytes()
    {
        var a = MakeBytes("a.bin", Encoding.UTF8.GetBytes("abcX"));
        var b = MakeBytes("b.bin", Encoding.UTF8.GetBytes("abcY"));

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.False(result.Identical);
        Assert.Equal(3, result.Offset);
        Assert.Equal((byte)'X', result.LeftByte);
        Assert.Equal((byte)'Y', result.RightByte);
    }

    [Fact]
    public void DiffFilesBinary_MultibyteContent_ByteLevelComparison()
    {
        // Разница только в байтах UTF-8-символов: побайтовое сравнение различает.
        var a = MakeBytes("a.bin", Encoding.UTF8.GetBytes("привет"));
        var b = MakeBytes("b.bin", Encoding.UTF8.GetBytes("привет!"));

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.False(result.Identical);
        Assert.Equal(12, result.Offset); // «привет» = 12 байт в UTF-8
    }

    [Fact]
    public void DiffFilesBinary_Truncation_StopsAtLimit()
    {
        // Лимит меньше содержимого: сравнение останавливается и помечает обрезку.
        var content = Encoding.UTF8.GetBytes(new string('A', 1000));
        var a = MakeBytes("a.bin", content);
        var b = MakeBytes("b.bin", content);

        var result = FileDiff.DiffFilesBinary(Fs, a, b, maxBytes: 512);

        Assert.True(result.Truncated);
    }

    [Fact]
    public void DiffFilesBinary_DifferentContentBeforeLimit_FindsDifference()
    {
        // Разница внутри лимита — находится даже при обрезке.
        var a = MakeBytes("a.bin", Encoding.UTF8.GetBytes(new string('A', 100)));
        var b = MakeBytes("b.bin", Encoding.UTF8.GetBytes(new string('A', 50) + "B" + new string('A', 50)));

        var result = FileDiff.DiffFilesBinary(Fs, a, b, maxBytes: 1024);

        Assert.False(result.Identical);
        Assert.False(result.Truncated);
        Assert.Equal(50, result.Offset);
        Assert.Equal((byte)'A', result.LeftByte);
        Assert.Equal((byte)'B', result.RightByte);
    }

    [Fact]
    public void DiffFilesBinary_FileNotFound_Throws()
    {
        var a = MakeBytes("a.bin", Encoding.UTF8.GetBytes("x"));

        Assert.Throws<FileNotFoundException>(() =>
            FileDiff.DiffFilesBinary(Fs, a, Path.Combine(Root, "нет.bin")));
    }

    [Fact]
    public void DiffFilesBinary_LargeIdenticalFiles_IdenticalWithinChunks()
    {
        // Файл больше размера чанка (64 КБ) и идентичен — сравнение чанками.
        var content = Encoding.UTF8.GetBytes(new string('Z', 150_000));
        var a = MakeBytes("big1.bin", content);
        var b = MakeBytes("big2.bin", content);

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.True(result.Identical);
    }

    [Fact]
    public void DiffFilesBinary_LargeFilesDifferenceInLastChunk()
    {
        // Разница в самом конце больших файлов — после нескольких чанков.
        var a = MakeBytes("big1.bin", Encoding.UTF8.GetBytes(new string('Q', 150_000)));
        var b = MakeBytes("big2.bin", Encoding.UTF8.GetBytes(new string('Q', 149_999) + "R"));

        var result = FileDiff.DiffFilesBinary(Fs, a, b);

        Assert.False(result.Identical);
        Assert.Equal(149_999, result.Offset);
        Assert.Equal((byte)'Q', result.LeftByte);
        Assert.Equal((byte)'R', result.RightByte);
    }
}
public class FileDiffTwoFsTests
{
    private static byte[] MakeBytes(params byte[] data) => data;

    private static void Seed(IFileSystem fs, string dir, string name, byte[] content)
    {
        fs.CreateDirectory(dir);
        fs.WriteAllBytes($"{dir}/{name}", content);
    }

    [Fact]
    public void DiffFilesBinary_TwoFileSystems_DetectsDifference()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        Seed(left, "/l", "a.bin", MakeBytes(1, 2, 3, 4));
        Seed(right, "/r", "a.bin", MakeBytes(1, 2, 9, 4));

        var result = FileDiff.DiffFilesBinary(left, "/l/a.bin", right, "/r/a.bin");

        Assert.False(result.Identical);
        Assert.Equal(2, result.Offset);
        Assert.Equal((byte)3, result.LeftByte);
        Assert.Equal((byte)9, result.RightByte);
    }

    [Fact]
    public void DiffFilesBinary_TwoFileSystems_IdenticalFiles()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        Seed(left, "/l", "a.bin", MakeBytes(1, 2, 3));
        Seed(right, "/r", "a.bin", MakeBytes(1, 2, 3));

        var result = FileDiff.DiffFilesBinary(left, "/l/a.bin", right, "/r/a.bin");

        Assert.True(result.Identical);
    }

    [Fact]
    public void DiffFiles_TwoFileSystems_LineDiff()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        left.CreateDirectory("/l");
        left.WriteAllBytes("/l/a.txt", System.Text.Encoding.UTF8.GetBytes("one\ntwo\nthree\n"));
        right.CreateDirectory("/r");
        right.WriteAllBytes("/r/a.txt", System.Text.Encoding.UTF8.GetBytes("one\ntwo\nchanged\n"));

        var lines = FileDiff.DiffFiles(left, "/l/a.txt", right, "/r/a.txt");

        Assert.Contains(lines, l => l.Kind == DiffLineKind.Same && l.Text == "one");
        Assert.Contains(lines, l => l.Kind == DiffLineKind.Removed && l.Text == "three");
        Assert.Contains(lines, l => l.Kind == DiffLineKind.Added && l.Text == "changed");
    }
}
