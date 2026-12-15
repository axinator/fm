using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class ShredServiceTests
{
    private static (IFileSystem fs, string dir) CreateFs()
    {
        var fs = new InMemoryFileSystem();
        var dir = "/shred";
        fs.CreateDirectory(dir);
        return (fs, dir);
    }

    [Fact]
    public void ShredFile_RemovesFile()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/secret.txt";
        fs.WriteAllBytes(file, new byte[100]);

        var result = new ShredService(fs).ShredFile(file);

        Assert.True(result.Succeeded);
        Assert.False(fs.Exists(file));
    }

    [Fact]
    public void ShredFile_MissingFile_Throws()
    {
        var (fs, dir) = CreateFs();
        Assert.Throws<FileNotFoundException>(() => new ShredService(fs).ShredFile(dir + "/ghost"));
    }

    [Fact]
    public void ShredFile_DirectoryPath_Throws()
    {
        var (fs, dir) = CreateFs();
        Assert.Throws<FileNotFoundException>(() => new ShredService(fs).ShredFile(dir));
    }

    [Fact]
    public void ShredFile_OverwritesContent_BeforeDelete()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/secret.txt";
        var data = new byte[200];
        new Random(1).NextBytes(data);
        fs.WriteAllBytes(file, data);

        // Детерминированный сервис: перезапись теми же байтами — файл удалён,
        // а значит перезапись случила (проверяем через отслеживающую ФС)
        var recorder = new RecordingFileSystem(fs);
        var result = new ShredService(recorder, random: new Random(7)).ShredFile(file);

        Assert.True(result.Succeeded);
        Assert.True(recorder.WrittenBytes(file) > 0);
        Assert.Contains(recorder.DeleteCalls, p => p == file);
    }

    [Fact]
    public void ShredFile_FastProfile_SinglePass()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/data.bin";
        fs.WriteAllBytes(file, new byte[1000]);
        var recorder = new RecordingFileSystem(fs);

        new ShredService(recorder, ShredProfile.Fast, random: new Random(2)).ShredFile(file);

        // Fast: один проход — записано ровно sizeof файла байт
        Assert.Equal(1000, recorder.WrittenBytes(file));
    }

    [Fact]
    public void ShredFile_DodProfile_ThreePasses()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/data.bin";
        fs.WriteAllBytes(file, new byte[1000]);
        var recorder = new RecordingFileSystem(fs);

        new ShredService(recorder, ShredProfile.Dod5220_3M, random: new Random(3)).ShredFile(file);

        // DoD 5220.22-M: три прохода — записано три размера файла
        Assert.Equal(3000, recorder.WrittenBytes(file));
    }

    [Fact]
    public void ShredFile_EmptyFile_JustDeleted()
    {
        var (fs, dir) = CreateFs();
        var file = dir + "/empty.bin";
        fs.WriteAllBytes(file, Array.Empty<byte>());

        var result = new ShredService(fs).ShredFile(file);

        Assert.True(result.Succeeded);
        Assert.False(fs.Exists(file));
    }

    [Fact]
    public void ShredDirectory_RemovesAllFilesRecursive()
    {
        var (fs, dir) = CreateFs();
        fs.CreateDirectory(dir + "/a/b");
        fs.WriteAllBytes(dir + "/f1.bin", new byte[10]);
        fs.WriteAllBytes(dir + "/a/f2.bin", new byte[20]);
        fs.WriteAllBytes(dir + "/a/b/f3.bin", new byte[30]);

        var result = new ShredService(fs).ShredDirectory(dir);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.ProcessedCount);
        Assert.False(fs.Exists(dir));
    }

    [Fact]
    public void ShredDirectory_MissingDir_Throws()
    {
        var (fs, _) = CreateFs();
        Assert.Throws<DirectoryNotFoundException>(() => new ShredService(fs).ShredDirectory("/ghost"));
    }

    [Fact]
    public void ShredDirectory_ReportsProgress()
    {
        var (fs, dir) = CreateFs();
        fs.CreateDirectory(dir + "/sub");
        fs.WriteAllBytes(dir + "/f1.bin", new byte[10]);
        fs.WriteAllBytes(dir + "/sub/f2.bin", new byte[20]);

        var reports = new List<TransferProgress>();
        var progress = new Progress<TransferProgress>(p => reports.Add(p));
        new ShredService(fs).ShredDirectory(dir, progress);

        SpinWait.SpinUntil(() => reports.Count >= 2, TimeSpan.FromSeconds(2));
        Assert.Equal(2, reports[^1].Total);
    }

    /// <summary>ФС-обёртка, считающая записанные байты и пути удаления.</summary>
    private sealed class RecordingFileSystem : IFileSystem
    {
        private readonly IFileSystem _inner;
        public List<string> DeleteCalls { get; } = new();
        private readonly Dictionary<string, long> _written = new();

        /// <summary>Добавить записанные байты к счётчику пути.</summary>
        public void AddWritten(string path, long bytes)
        {
            _written[path] = _written.GetValueOrDefault(path) + bytes;
        }

        public RecordingFileSystem(IFileSystem inner) => _inner = inner;

        /// <summary>Сколько байт записано в указанный путь.</summary>
        public long WrittenBytes(string path) => _written.TryGetValue(path, out var b) ? b : 0;
        public System.Collections.Generic.IReadOnlyList<string> GetRoots() => _inner.GetRoots();
        public FileEntry? GetFileInfo(string path) => _inner.GetFileInfo(path);
        public bool Exists(string path) => _inner.Exists(path);
        public bool IsDirectory(string path) => _inner.IsDirectory(path);
        public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) => _inner.ListDirectory(path, options);
        public void CreateDirectory(string path) => _inner.CreateDirectory(path);
        public bool CreateFile(string path) => _inner.CreateFile(path);
        public void Move(string source, string dest) => _inner.Move(source, dest);
        public void Move(string source, string dest, bool overwrite) => _inner.Move(source, dest, overwrite);
        public void CopyFile(string sourceFile, string destFile, bool overwrite) => _inner.CopyFile(sourceFile, destFile, overwrite);
        public void CopyDirectory(string sourceDir, string destDir, bool overwrite) => _inner.CopyDirectory(sourceDir, destDir, overwrite);
        public void DeleteFile(string path) { DeleteCalls.Add(path); _inner.DeleteFile(path); }
        public void DeleteDirectory(string path) => _inner.DeleteDirectory(path);
        public long GetFreeSpace(string path) => _inner.GetFreeSpace(path);
        public string ReadAllText(string path) => _inner.ReadAllText(path);
        public void WriteAllText(string path, string text) => _inner.WriteAllText(path, text);
        public byte[] ReadAllBytes(string path) => _inner.ReadAllBytes(path);
        public void WriteAllBytes(string path, byte[] data)
        {
            _written[path] = _written.GetValueOrDefault(path) + data.Length;
            _inner.WriteAllBytes(path, data);
        }
        public System.IO.Stream OpenRead(string path) => _inner.OpenRead(path);
        public System.IO.Stream OpenWrite(string path) => new CountingStream(_inner.OpenWrite(path), this, path);
        public FiFM.Core.FsCapabilities Capabilities => _inner.Capabilities;
    }

    /// <summary>Поток-счётчик записанных байт.</summary>
    private sealed class CountingStream : System.IO.Stream
    {
        private readonly System.IO.Stream _inner;
        private readonly RecordingFileSystem _owner;
        private readonly string _path;

        public CountingStream(System.IO.Stream inner, RecordingFileSystem owner, string path)
        { _inner = inner; _owner = owner; _path = path; }

        public override void Write(byte[] buffer, int offset, int count)
        {
            _owner.AddWritten(_path, count);
            _inner.Write(buffer, offset, count);
        }

        public override void Flush() => _inner.Flush();
        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => true;
        public override long Length => _inner.Length;
        public override long Position { get => _inner.Position; set => _inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, System.IO.SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        protected override void Dispose(bool disposing) { _inner.Dispose(); base.Dispose(disposing); }
    }
}