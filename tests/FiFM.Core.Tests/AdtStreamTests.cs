using System.Text;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты именованных потоков NTFS (META-03): запись/чтение/перечисление/удаление.
/// Выполняются только в Windows на реальной ФС.
/// </summary>
public class AdtStreamTests : TempDirFixture
{

    

    [Fact]
    public void WriteAndRead_RoundTrip()
    {
        if (!RealFileSystem.AdtSupported) return; // пропуск на других ОС
        var file = MakeFile("adt.txt");
        var fs = Fs;
        var data = Encoding.UTF8.GetBytes("секретный поток");

        fs.WriteAdtStream(file, "secret", data);
        var read = fs.ReadAdtStream(file, "secret");

        Assert.Equal(data, read);
    }

    [Fact]
    public void MainFile_UnchangedByStream()
    {
        if (!RealFileSystem.AdtSupported) return;
        var file = MakeFile("main.txt", "основное");
        var fs = Fs;

        fs.WriteAdtStream(file, "meta", Encoding.UTF8.GetBytes("x"));

        Assert.Equal("основное", fs.ReadAllText(file));
    }

    [Fact]
    public void StreamExists_BeforeAfter()
    {
        if (!RealFileSystem.AdtSupported) return;
        var file = MakeFile("exists.txt");
        var fs = Fs;

        Assert.False(fs.AdtStreamExists(file, "tmp"));
        fs.WriteAdtStream(file, "tmp", [1, 2, 3]);
        Assert.True(fs.AdtStreamExists(file, "tmp"));
    }

    [Fact]
    public void ListAdtStreams_FindsWrittenStream()
    {
        if (!RealFileSystem.AdtSupported) return;
        var file = MakeFile("list.txt");
        var fs = Fs;

        fs.WriteAdtStream(file, "alpha", [1]);
        var streams = fs.ListAdtStreams(file);

        Assert.Contains("alpha", streams, StringComparer.Ordinal);
    }

    [Fact]
    public void DeleteAdtStream_Removes()
    {
        if (!RealFileSystem.AdtSupported) return;
        var file = MakeFile("del.txt");
        var fs = Fs;
        fs.WriteAdtStream(file, "gone", [1]);

        Assert.True(fs.DeleteAdtStream(file, "gone"));
        Assert.False(fs.AdtStreamExists(file, "gone"));
        Assert.False(fs.DeleteAdtStream(file, "gone")); // повторное удаление — false
    }

    [Fact]
    public void WriteAdtStream_InvalidStreamName_Throws()
    {
        if (!RealFileSystem.AdtSupported) return;
        var file = MakeFile("bad.txt");
        var fs = Fs;

        Assert.Throws<ArgumentException>(() => fs.WriteAdtStream(file, "a:b", [1]));
        Assert.Throws<ArgumentException>(() => fs.WriteAdtStream(file, "a*b", [1]));
    }

    [Fact]
    public void WriteAdtStream_MissingFile_Throws()
    {
        if (!RealFileSystem.AdtSupported) return;
        var fs = Fs;
        var missing = Path.Combine(Root, "нет-такого.txt");

        Assert.Throws<FileNotFoundException>(() => fs.WriteAdtStream(missing, "s", [1]));
    }
}
