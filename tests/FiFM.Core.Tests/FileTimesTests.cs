using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты META-01 — изменение дат/времени (этап 25):
/// рекорд FileTimes (диапазон годов, дата создания), чтение/установка дат
/// через RealFileSystem и InMemoryFileSystem, семантика null = «оставить»,
/// FileTimesService (флаг capabilities, валидация, пакетный режим).
/// </summary>
public class FileTimesTests : TempDirFixture
{
    private static readonly DateTime FixedUtc = new(2024, 5, 17, 12, 34, 56, DateTimeKind.Utc);

    // ==================== Рекорд FileTimes ====================

    [Fact]
    public void FileTimes_HasCreation_МинимумЗначитНетДатыСоздания()
    {
        var t = new FileTimes(DateTime.MinValue, FixedUtc, FixedUtc);
        Assert.False(t.HasCreation);

        var t2 = new FileTimes(FixedUtc, FixedUtc, FixedUtc);
        Assert.True(t2.HasCreation);
    }

    [Theory]
    [InlineData(1601, true)]
    [InlineData(9999, true)]
    [InlineData(2024, true)]
    [InlineData(1600, false)]
    [InlineData(1000, false)]
    public void FileTimes_IsValidYear_ГраницыДиапазона(int year, bool expected)
    {
        Assert.Equal(expected, FileTimes.IsValidYear(new DateTime(year, 1, 1)));
    }

    [Fact]
    public void FileTimes_IsValid_ПроверяетКомплектДат()
    {
        var ok = new FileTimes(FixedUtc, FixedUtc, FixedUtc);
        Assert.True(ok.IsValid());

        var bad = new FileTimes(new DateTime(1000, 1, 1), FixedUtc, FixedUtc);
        Assert.False(bad.IsValid());
    }

    // ==================== RealFileSystem ====================

    [Fact]
    public void RealFileSystem_GetFileTimes_ЧитаетДатыФайла()
    {
        var path = MakeFile("a.txt");

        var times = Fs.GetFileTimes(path);

        Assert.True(times.LastWrite >= DateTime.UtcNow.AddMinutes(-1));
        Assert.Equal(DateTimeKind.Utc, times.LastWrite.Kind);
        Assert.Equal(DateTimeKind.Utc, times.LastAccess.Kind);
    }

    [Fact]
    public void RealFileSystem_SetFileTimes_УстанавливаетДатуЗаписи()
    {
        var path = MakeFile("b.txt");

        Fs.SetFileTimes(path, null, null, FixedUtc);

        var times = Fs.GetFileTimes(path);
        Assert.Equal(FixedUtc, times.LastWrite);
    }

    [Fact]
    public void RealFileSystem_SetFileTimes_NullОставляетПрочиеДаты()
    {
        var path = MakeFile("c.txt");
        File.SetLastWriteTimeUtc(path, FixedUtc);

        Fs.SetFileTimes(path, null, null, FixedUtc.AddHours(1));

        var times = Fs.GetFileTimes(path);
        Assert.Equal(FixedUtc.AddHours(1), times.LastWrite);
        // Дата доступа не запрашивалась и осталась своей
        Assert.True(times.LastAccess >= DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public void RealFileSystem_SetFileTimes_КаталогПоддерживается()
    {
        var dir = MakeDir("dir1");

        Fs.SetFileTimes(dir, null, null, FixedUtc);

        Assert.Equal(FixedUtc, Directory.GetLastWriteTimeUtc(dir));
    }

    [Fact]
    public void RealFileSystem_GetFileTimes_НетФайла_БросаетFileNotFound()
    {
        var missing = Path.Combine(Root, "нет.txt");
        Assert.Throws<FileNotFoundException>(() => Fs.GetFileTimes(missing));
    }

    [Fact]
    public void RealFileSystem_SetFileTimes_НетФайла_БросаетFileNotFound()
    {
        var missing = Path.Combine(Root, "нет.txt");
        Assert.Throws<FileNotFoundException>(() => Fs.SetFileTimes(missing, null, null, FixedUtc));
    }

    [Fact]
    public void RealFileSystem_ПоддерживаетДаты_ФлагCapabilities()
    {
        Assert.True(Fs.Capabilities.SupportsFileTimes);
    }

    // ==================== InMemoryFileSystem ====================

    [Fact]
    public void InMemory_ФлагПоддержкиДат_Объявлен()
    {
        var fs = new InMemoryFileSystem();
        Assert.True(fs.Capabilities.Has(FsCapabilityKind.FileTimes));
    }

    [Fact]
    public void InMemory_SetFileTimes_ЧтениеОбратно()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");

        fs.SetFileTimes("/a.txt", null, FixedUtc, null);

        var times = fs.GetFileTimes("/a.txt");
        Assert.Equal(FixedUtc, times.LastAccess);
    }

    [Fact]
    public void InMemory_SetFileTimes_ВсеNull_БросаетArgumentException()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");

        Assert.Throws<ArgumentException>(() => fs.SetFileTimes("/a.txt", null, null, null));
    }

    [Fact]
    public void InMemory_Move_ПереноситДаты()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");
        fs.SetFileTimes("/a.txt", null, FixedUtc, FixedUtc);

        fs.Move("/a.txt", "/b.txt");

        var times = fs.GetFileTimes("/b.txt");
        Assert.Equal(FixedUtc, times.LastAccess);
        Assert.Equal(FixedUtc, times.LastWrite);
    }

    [Fact]
    public void InMemory_Copy_ПереноситДаты()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");
        fs.SetFileTimes("/a.txt", FixedUtc, FixedUtc, FixedUtc);

        fs.CopyFile("/a.txt", "/b.txt", overwrite: false);

        var times = fs.GetFileTimes("/b.txt");
        Assert.Equal(FixedUtc, times.Created);
    }

    [Fact]
    public void InMemory_GetFileTimes_КаталогБезЯвныхДат_НеПадает()
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory("/dir");

        var times = fs.GetFileTimes("/dir");
        Assert.True(times.LastWrite > DateTime.MinValue);
    }

    [Fact]
    public void InMemory_GetFileTimes_НетЭлемента_БросаетFileNotFound()
    {
        var fs = new InMemoryFileSystem();
        Assert.Throws<FileNotFoundException>(() => fs.GetFileTimes("/нет.txt"));
    }

    // ==================== FileTimesService ====================

    [Fact]
    public void Service_Supports_ПоФлагуCapabilities()
    {
        Assert.True(FileTimesService.Supports(new InMemoryFileSystem()));
        Assert.True(FileTimesService.Supports(Fs));
        Assert.False(FileTimesService.Supports(new MinimalFs()));
    }

    [Fact]
    public void Service_Set_БезПоддержки_БросаетNotSupportedException()
    {
        var service = new FileTimesService();
        Assert.Throws<NotSupportedException>(() => service.Set(new MinimalFs(), "/x", null, FixedUtc, null));
        Assert.Throws<NotSupportedException>(() => service.Get(new MinimalFs(), "/x"));
    }

    [Fact]
    public void Service_Set_ВсеДатыNull_БросаетArgumentException()
    {
        var service = new FileTimesService();
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");

        Assert.Throws<ArgumentException>(() => service.Set(fs, "/a.txt", null, null, null));
    }

    [Fact]
    public void Service_Set_ГодВнеДиапазона_БросаетArgumentException()
    {
        var service = new FileTimesService();
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");

        // год ниже нижнее границы 1601
        Assert.Throws<ArgumentException>(
            () => service.Set(fs, "/a.txt", new DateTime(1600, 1, 1), null, null));
    }

    [Fact]
    public void Service_ApplyBatch_ЧастичныйУспех_НеПрерываетОбработку()
    {
        var service = new FileTimesService();
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");
        fs.SeedFile("/b.txt", "y");

        var result = service.ApplyBatch(fs, ["/a.txt", "/нет.txt", "/b.txt"], null, FixedUtc, null);

        Assert.Equal(2, result.Succeeded);
        Assert.Equal(1, result.Failed);
        Assert.False(result.AllOk);
        Assert.Contains("/нет.txt", result.Errors[0]);
        Assert.Equal(FixedUtc, fs.GetFileTimes("/a.txt").LastAccess);
    }

    [Fact]
    public void Service_ApplyBatch_ВсеУспешно_AllOk()
    {
        var service = new FileTimesService();
        var fs = new InMemoryFileSystem();
        fs.SeedFile("/a.txt", "x");

        var result = service.ApplyBatch(fs, ["/a.txt"], null, null, FixedUtc);

        Assert.True(result.AllOk);
        Assert.Equal(1, result.Succeeded);
        Assert.Empty(result.Errors);
    }

    // ==================== Вспомогательные типы ====================

    /// <summary>Минимальная ФС без поддержки дат — для проверки деградации.</summary>
    private sealed class MinimalFs : IFileSystem
    {
        /// <summary>Пустой набор возможностей — даты не поддерживаются.</summary>
        public FsCapabilities Capabilities => new(FsCapabilityKind.None);
        public IReadOnlyList<string> GetRoots() => [];
        public bool Exists(string path) => false;
        public bool IsDirectory(string path) => false;
        public IReadOnlyList<FileEntry> ListDirectory(string path, DirectoryListOptions options) => [];
        public void CreateDirectory(string path) { }
        public bool CreateFile(string path) => false;
        public void Move(string source, string dest) { }
        public void CopyFile(string sourceFile, string destFile, bool overwrite) { }
        public void CopyDirectory(string sourceDir, string destDir, bool overwrite) { }
        public void DeleteFile(string path) { }
        public void DeleteDirectory(string path) { }
        public long GetFreeSpace(string path) => 0;
        public string ReadAllText(string path) => "";
        public byte[] ReadAllBytes(string path) => [];
        public void WriteAllBytes(string path, byte[] data) { }
        public void WriteAllText(string path, string text) { }
    }
}
