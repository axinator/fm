using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сессии редактора (EDIT-02): автосохранение по простою,
/// флаг «грязного» текста, обнаружение внешних изменений файла,
/// а также GetFileInfo в IFileSystem.
/// </summary>
public class EditorSessionTests
{
    /// <summary>Автосохранение не нужно, пока текст не «грязный».</summary>
    [Fact]
    public void ShouldAutoSave_False_WhenNotDirty()
    {
        var session = new EditorSession("/a.txt", 10, new DateTime(2025, 1, 1));
        Assert.False(session.ShouldAutoSave(DateTime.Now));
    }

    /// <summary>До истечения интервала автосохранение не нужно.</summary>
    [Fact]
    public void ShouldAutoSave_False_BeforeInterval()
    {
        var session = new EditorSession("/a.txt", 10, DateTime.MinValue, autoSaveIntervalMs: 2000);
        var edit = new DateTime(2025, 1, 1, 12, 0, 0);
        session.MarkDirty(edit);
        Assert.False(session.ShouldAutoSave(edit.AddMilliseconds(1999)));
    }

    /// <summary>После интервала простоя автосохранение нужно.</summary>
    [Fact]
    public void ShouldAutoSave_True_AfterInterval_WhenDirty()
    {
        var session = new EditorSession("/a.txt", 10, DateTime.MinValue, autoSaveIntervalMs: 2000);
        var edit = new DateTime(2025, 1, 1, 12, 0, 0);
        session.MarkDirty(edit);
        Assert.True(session.ShouldAutoSave(edit.AddMilliseconds(2000)));
        Assert.True(session.ShouldAutoSave(edit.AddSeconds(10)));
    }

    /// <summary>Интервал 0 — автосохранение отключено.</summary>
    [Fact]
    public void ShouldAutoSave_False_WhenIntervalZero()
    {
        var session = new EditorSession("/a.txt", 10, DateTime.MinValue, autoSaveIntervalMs: 0);
        session.MarkDirty(new DateTime(2025, 1, 1));
        Assert.False(session.ShouldAutoSave(new DateTime(2025, 1, 1).AddHours(1)));
    }

    /// <summary>Новая правка перезапускает отсчёт интервала.</summary>
    [Fact]
    public void ShouldAutoSave_RestartsAfterNewEdit()
    {
        var session = new EditorSession("/a.txt", 10, DateTime.MinValue, autoSaveIntervalMs: 2000);
        var edit = new DateTime(2025, 1, 1, 12, 0, 0);
        session.MarkDirty(edit);
        session.MarkSaved(20, edit.AddSeconds(3), edit.AddSeconds(3)); // сохранение
        session.MarkDirty(edit.AddSeconds(3)); // новая правка — отсчёт заново
        Assert.False(session.ShouldAutoSave(edit.AddSeconds(4)));
        Assert.True(session.ShouldAutoSave(edit.AddSeconds(6)));
    }

    /// <summary>MarkSaved чистит флаг и обновляет снимок диска.</summary>
    [Fact]
    public void MarkSaved_ClearsDirty_UpdatesSnapshot()
    {
        var session = new EditorSession("/a.txt", 10, new DateTime(2025, 1, 1));
        session.MarkDirty(new DateTime(2025, 1, 1, 12, 0, 0));
        var saved = new DateTime(2025, 1, 1, 12, 5, 0);
        session.MarkSaved(42, saved, saved);
        Assert.False(session.IsDirty);
        Assert.Equal(42, session.DiskSize);
        Assert.Equal(saved, session.DiskModified);
    }

    /// <summary>Внешнее изменение определяется по размеру файла.</summary>
    [Fact]
    public void IsExternallyModified_True_WhenSizeDiffers()
    {
        var modified = new DateTime(2025, 1, 1, 12, 0, 0);
        var session = new EditorSession("/a.txt", 10, modified);
        Assert.True(session.IsExternallyModified(11, modified));
    }

    /// <summary>Внешнее изменение определяется по времени изменения.</summary>
    [Fact]
    public void IsExternallyModified_True_WhenModifiedDiffers()
    {
        var modified = new DateTime(2025, 1, 1, 12, 0, 0);
        var session = new EditorSession("/a.txt", 10, modified);
        Assert.True(session.IsExternallyModified(10, modified.AddSeconds(1)));
    }

    /// <summary>Совпадение размера и времени — внешних изменений нет.</summary>
    [Fact]
    public void IsExternallyModified_False_WhenIdentical()
    {
        var modified = new DateTime(2025, 1, 1, 12, 0, 0);
        var session = new EditorSession("/a.txt", 10, modified);
        Assert.False(session.IsExternallyModified(10, modified));
    }

    /// <summary>Пока текст «грязный», внешние изменения не сообщаются.</summary>
    [Fact]
    public void IsExternallyModified_False_WhenDirty()
    {
        var modified = new DateTime(2025, 1, 1, 12, 0, 0);
        var session = new EditorSession("/a.txt", 10, modified);
        session.MarkDirty(new DateTime(2025, 1, 1, 12, 1, 0));
        Assert.False(session.IsExternallyModified(999, modified.AddHours(1)));
    }

    /// <summary>GetFileInfo находит файл и возвращает null для отсутствующего.</summary>
    [Fact]
    public void GetFileInfo_FindsFile_AndNullForMissing()
    {
        var mem = new InMemoryFileSystem();
        mem.SeedDirectory("/work");
        mem.SeedFile("/work/a.txt", "data");
        // Вызов через интерфейс: методы по умолчанию доступны только через IFileSystem
        IFileSystem fs = mem;
        var info = fs.GetFileInfo("/work/a.txt");
        Assert.NotNull(info);
        Assert.Equal("a.txt", info!.Name);
        Assert.Equal(4, info.Size);
        Assert.Null(fs.GetFileInfo("/work/missing.txt"));
    }
}