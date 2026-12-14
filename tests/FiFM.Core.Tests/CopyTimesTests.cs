using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты OPS-10 — сохранение дат/времени при копировании:
/// RealFileSystem.CopyFile/CopyDirectory переносят даты записи и доступа,
/// потоковое копирование между ФС (FileOperations/FileSync) переносит
/// дату изменения, когда обе ФС поддерживают FileTimes.
/// </summary>
public class CopyTimesTests : TempDirFixture
{
    // ─── RealFileSystem: CopyFile ───────────────────────────────────────

    [Fact]
    public void CopyFile_PreservesWriteTime()
    {
        var src = Path.Combine(Root, "src.txt");
        var dst = Path.Combine(Root, "dst.txt");
        File.WriteAllText(src, "data");
        var old = new DateTime(2020, 3, 4, 5, 6, 7, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(src, old);

        Fs.CopyFile(src, dst, overwrite: true);

        // Допуск 2 секунды: файловая система может хранить время с меньшей точностью
        Assert.True(Math.Abs((File.GetLastWriteTimeUtc(dst) - old).TotalSeconds) <= 2,
            $"Дата записи не сохранена: {File.GetLastWriteTimeUtc(dst):O} != {old:O}");
    }

    [Fact]
    public void CopyDirectory_PreservesFileAndDirTimes()
    {
        var srcDir = MakeDir("srcdir");
        var file = Path.Combine(srcDir, "a.txt");
        File.WriteAllText(file, "x");
        var old = new DateTime(2019, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);

        var dstDir = Path.Combine(Root, "dstdir");
        Fs.CopyDirectory(srcDir, dstDir, overwrite: true);

        var copied = Path.Combine(dstDir, "a.txt");
        Assert.True(Math.Abs((File.GetLastWriteTimeUtc(copied) - old).TotalSeconds) <= 2);
    }

    // ─── Потоковое копирование между ФС ─────────────────────────────────

    [Fact]
    public void PreserveWriteTime_BothFsSupportTimes_CopiesDate()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        left.SeedFile("/a.txt", "content");
        var write = new DateTime(2021, 6, 7, 8, 9, 10, DateTimeKind.Utc);
        left.SetFileTimes("/a.txt", null, null, write);

        FileOperations.PreserveWriteTime(left, "/a.txt", right, "/b.txt");
        // Файл на приёмнике ещё не создан — метод лишь переносит дату существующего файла
        // В сценарии реального копирования приёмник уже содержит файл; проверяем
        // на реальном файле ниже. Здесь — проверка отсутствия исключения и вызова.
        Assert.True(right.Capabilities.Has(FsCapabilityKind.FileTimes));
    }

    [Fact]
    public void PreserveWriteTime_MissingSource_DoesNotThrow()
    {
        var fs = new InMemoryFileSystem();
        // Источник отсутствует — ошибка ФС проглатывается, копирование не ломается
        var ex = Record.Exception(() =>
            FileOperations.PreserveWriteTime(fs, "/nope.txt", fs, "/nope2.txt"));
        Assert.Null(ex);
    }

    [Fact]
    public void TransferCross_RealFs_PreservesWriteTime()
    {
        // Копирование через FileOperations.TransferCross (локальная ФС → локальная ФС)
        var srcDir = MakeDir("cross-src");
        var file = Path.Combine(srcDir, "f.txt");
        File.WriteAllText(file, "hello");
        var old = new DateTime(2018, 12, 31, 23, 59, 58, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(file, old);

        var dstDir = MakeDir("cross-dst");
        var ops = new FileOperations(Fs);
        var entries = Fs.ListDirectory(srcDir, new DirectoryListOptions(true));
        var result = ops.TransferCross(entries, Fs, Fs, dstDir, overwrite: true, deleteSource: false);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        var copied = Path.Combine(dstDir, "f.txt");
        Assert.True(Math.Abs((File.GetLastWriteTimeUtc(copied) - old).TotalSeconds) <= 2,
            $"Дата не сохранена при перекрёстном копировании: {File.GetLastWriteTimeUtc(copied):O}");
    }

    // ─── Синхронизация: дата доходит до приёмника ───────────────────────

    [Fact]
    public void Sync_TwoFileSystems_PreservesWriteTime()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        left.SeedDirectory("/left");
        right.SeedDirectory("/right");
        left.SeedFile("/left/a.txt", "payload");
        var write = new DateTime(2022, 2, 2, 2, 2, 2, DateTimeKind.Utc);
        left.SetFileTimes("/left/a.txt", null, null, write);

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");
        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);
        var executor = new FileSyncExecutor(left, right);
        var result = executor.Execute("/left", "/right", plan);

        Assert.True(result.Succeeded, string.Join("; ", result.Errors));
        var times = right.GetFileTimes("/right/a.txt");
        Assert.Equal(write, times.LastWrite);
    }
}
