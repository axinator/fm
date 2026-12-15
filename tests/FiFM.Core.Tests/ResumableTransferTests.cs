using System.Text;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class ResumableTransferTests
{
    [Fact]
    public void Constructor_MissingFile_Throws()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<FileNotFoundException>(() => new ResumableTransfer(fs, "/missing.txt"));
    }

    [Fact]
    public void ReadChunk_FromBeginning_ReadsAll()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "Hello, World!");

        using var transfer = new ResumableTransfer(fs, "/file.txt");
        var buffer = new byte[100];
        var read = transfer.ReadChunk(buffer, buffer.Length);

        Assert.Equal(13, read);
        Assert.Equal("Hello, World!", Encoding.UTF8.GetString(buffer, 0, read));
        Assert.Equal(13, transfer.Offset);
    }

    [Fact]
    public void ReadChunk_WithOffset_SkipsPrefix()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "0123456789");

        using var transfer = new ResumableTransfer(fs, "/file.txt", offset: 5);
        var buffer = new byte[10];
        var read = transfer.ReadChunk(buffer, buffer.Length);

        Assert.Equal(5, read);
        Assert.Equal("56789", Encoding.UTF8.GetString(buffer, 0, read));
        Assert.Equal(10, transfer.Offset);
    }

    [Fact]
    public void ReadChunk_MultipleCalls_ReadsSequentially()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "ABCDEFGHIJ");

        using var transfer = new ResumableTransfer(fs, "/file.txt");
        var buffer = new byte[3];
        var total = 0;
        int read;
        while ((read = transfer.ReadChunk(buffer, buffer.Length)) > 0)
            total += read;

        Assert.Equal(10, total);
        Assert.Equal(10, transfer.Offset);
    }

    [Fact]
    public void Skip_AdvancesOffset()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "0123456789");

        using var transfer = new ResumableTransfer(fs, "/file.txt");
        transfer.Skip(5);

        Assert.Equal(5, transfer.Offset);
        var buffer = new byte[10];
        var read = transfer.ReadChunk(buffer, buffer.Length);
        Assert.Equal(5, read);
        Assert.Equal("56789", Encoding.UTF8.GetString(buffer, 0, read));
    }

    [Fact]
    public void TotalSize_ReturnsFileLength()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "12345");

        using var transfer = new ResumableTransfer(fs, "/file.txt");
        Assert.Equal(5, transfer.TotalSize);
    }

    [Fact]
    public void Dispose_CalledTwice_IsSafe()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "data");

        var transfer = new ResumableTransfer(fs, "/file.txt");
        transfer.Dispose();
        transfer.Dispose();
    }

    [Fact]
    public void ReadChunk_AfterDispose_Throws()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "data");

        var transfer = new ResumableTransfer(fs, "/file.txt");
        transfer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => transfer.ReadChunk(new byte[10], 10));
    }
}

public class ResumableWriterTests
{
    [Fact]
    public void Write_BuffersData()
    {
        var fs = new InMemoryFileSystem();
        using var writer = new ResumableWriter(fs, "/file.txt");

        var data = Encoding.UTF8.GetBytes("Hello");
        writer.Write(data, 0, data.Length);

        Assert.Equal(5, writer.BufferedBytes);
    }

    [Fact]
    public void Complete_CreatesFile()
    {
        var fs = new InMemoryFileSystem();
        using var writer = new ResumableWriter(fs, "/file.txt");

        var data = Encoding.UTF8.GetBytes("content");
        writer.Write(data, 0, data.Length);
        writer.Complete();

        Assert.True(fs.Exists("/file.txt"));
        Assert.Equal("content", fs.ReadAllText("/file.txt"));
    }

    [Fact]
    public void Complete_AppendsToExisting()
    {
        var fs = new InMemoryFileSystem();
        fs.WriteAllText("/file.txt", "First");

        using var writer = new ResumableWriter(fs, "/file.txt");
        var data = Encoding.UTF8.GetBytes("Second");
        writer.Write(data, 0, data.Length);
        writer.Complete();

        Assert.Equal("FirstSecond", fs.ReadAllText("/file.txt"));
    }

    [Fact]
    public void Cancel_ClearsBuffer()
    {
        var fs = new InMemoryFileSystem();
        using var writer = new ResumableWriter(fs, "/file.txt");

        var data = Encoding.UTF8.GetBytes("data");
        writer.Write(data, 0, data.Length);
        Assert.Equal(4, writer.BufferedBytes);

        writer.Cancel();
        Assert.Equal(0, writer.BufferedBytes);
    }

    [Fact]
    public void Complete_AfterCancel_WritesEmpty()
    {
        var fs = new InMemoryFileSystem();
        using var writer = new ResumableWriter(fs, "/file.txt");

        writer.Cancel();
        writer.Complete();

        Assert.True(fs.Exists("/file.txt"));
        Assert.Equal("", fs.ReadAllText("/file.txt"));
    }

    [Fact]
    public void WriteLine_AppendsNewline()
    {
        var fs = new InMemoryFileSystem();
        using var writer = new ResumableWriter(fs, "/file.txt");

        writer.WriteLine("Line1");
        writer.WriteLine("Line2");
        writer.Complete();

        var content = fs.ReadAllText("/file.txt");
        Assert.Contains("Line1", content);
        Assert.Contains("Line2", content);
        Assert.Contains(Environment.NewLine, content);
    }

    [Fact]
    public void Complete_MultipleCalls_IsSafe()
    {
        var fs = new InMemoryFileSystem();
        var writer = new ResumableWriter(fs, "/file.txt");
        writer.Write(Encoding.UTF8.GetBytes("data"), 0, 4);
        writer.Complete();
        writer.Complete(); // повторный вызов безопасен
        Assert.Equal("data", fs.ReadAllText("/file.txt"));
        writer.Dispose();
    }

    [Fact]
    public void Dispose_CalledTwice_IsSafe()
    {
        var fs = new InMemoryFileSystem();
        var writer = new ResumableWriter(fs, "/file.txt");
        writer.Dispose();
        writer.Dispose();
    }

    [Fact]
    public void ResumePartialTransfer_Works()
    {
        // Симуляция: файл передан наполовину, обрыв, докачка второй половины
        var fs = new InMemoryFileSystem();
        var fullContent = "0123456789ABCDEF";

        // Первая попытка: переданы первые 8 байт
        using (var writer1 = new ResumableWriter(fs, "/partial.bin"))
        {
            writer1.Write(Encoding.UTF8.GetBytes(fullContent[..8]), 0, 8);
            writer1.Complete(); // имитация успешной записи первой части
        }

        // Обрыв: вторая часть не передана
        Assert.Equal(fullContent[..8], fs.ReadAllText("/partial.bin"));

        // Докачка: пишем остаток
        using (var writer2 = new ResumableWriter(fs, "/partial.bin"))
        {
            writer2.Write(Encoding.UTF8.GetBytes(fullContent[8..]), 0, 8);
            writer2.Complete();
        }

        Assert.Equal(fullContent, fs.ReadAllText("/partial.bin"));
    }
}