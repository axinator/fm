using System.Text;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

public class OperationJournalTests
{
    [Fact]
    public void Record_AddsEntry()
    {
        var journal = new OperationJournal();
        var entry = journal.Record("Тестовая операция");

        Assert.Single(journal.Entries);
        Assert.Equal("Тестовая операция", entry.Title);
        Assert.Equal(1, entry.Id);
    }

    [Fact]
    public void Record_WithUndoAction_MarksCanUndo()
    {
        var journal = new OperationJournal();
        var entry = journal.Record("Операция", () => { }, "Отмена");

        Assert.True(entry.CanUndo);
        Assert.Equal("Отмена", entry.UndoDescription);
    }

    [Fact]
    public void Record_WithoutUndoAction_CannotUndo()
    {
        var journal = new OperationJournal();
        var entry = journal.Record("Операция");

        Assert.False(entry.CanUndo);
        Assert.Null(entry.UndoDescription);
    }

    [Fact]
    public void Entries_OrdersNewestFirst()
    {
        var journal = new OperationJournal();
        journal.Record("Первая");
        journal.Record("Вторая");
        journal.Record("Третья");

        var entries = journal.Entries;
        Assert.Equal(3, entries.Count);
        Assert.Equal("Третья", entries[0].Title);
        Assert.Equal("Первая", entries[2].Title);
    }

    [Fact]
    public void Capacity_LimitsEntries()
    {
        var journal = new OperationJournal(capacity: 2);
        journal.Record("Первая");
        journal.Record("Вторая");
        journal.Record("Третья");

        Assert.Equal(2, journal.Entries.Count);
        Assert.Equal("Третья", journal.Entries[0].Title);
        Assert.Equal("Вторая", journal.Entries[1].Title);
    }

    [Fact]
    public void UndoLast_ExecutesUndoAction()
    {
        var journal = new OperationJournal();
        var executed = false;
        journal.Record("Операция", () => executed = true, "Отмена");

        var undone = journal.UndoLast();

        Assert.NotNull(undone);
        Assert.True(executed);
        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void UndoLast_SkipsNonUndoable()
    {
        var journal = new OperationJournal();
        journal.Record("Нельзя отменить");
        var executed = false;
        journal.Record("Можно", () => executed = true);

        var undone = journal.UndoLast();

        Assert.NotNull(undone);
        Assert.Equal("Можно", undone.Title);
        Assert.True(executed);
        Assert.Single(journal.Entries);
        Assert.Equal("Нельзя отменить", journal.Entries[0].Title);
    }

    [Fact]
    public void UndoLast_NoUndoableEntries_ReturnsNull()
    {
        var journal = new OperationJournal();
        journal.Record("Нельзя");

        var undone = journal.UndoLast();

        Assert.Null(undone);
    }

    [Fact]
    public void CanUndoLast_ReflectsState()
    {
        var journal = new OperationJournal();
        Assert.False(journal.CanUndoLast);

        journal.Record("Нельзя");
        Assert.False(journal.CanUndoLast);

        journal.Record("Можно", () => { });
        Assert.True(journal.CanUndoLast);
    }

    [Fact]
    public void Recorded_Event_Fires()
    {
        var journal = new OperationJournal();
        JournalEntry? recorded = null;
        journal.Recorded += e => recorded = e;

        journal.Record("Тест");

        Assert.NotNull(recorded);
        Assert.Equal("Тест", recorded.Title);
    }

    [Fact]
    public void Undone_Event_Fires()
    {
        var journal = new OperationJournal();
        JournalEntry? undone = null;
        journal.Undone += e => undone = e;

        journal.Record("Тест", () => { });
        journal.UndoLast();

        Assert.NotNull(undone);
        Assert.Equal("Тест", undone.Title);
    }

    [Fact]
    public void Clear_RemovesAllEntries()
    {
        var journal = new OperationJournal();
        journal.Record("Первая");
        journal.Record("Вторая");

        journal.Clear();

        Assert.Empty(journal.Entries);
    }

    [Fact]
    public void InvalidCapacity_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new OperationJournal(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new OperationJournal(-1));
    }
}

public class JournalingFileSystemTests
{
    private static InMemoryFileSystem SeedFiles(params (string Path, string Content)[] files)
    {
        var fs = new InMemoryFileSystem();
        fs.CreateDirectory("/dir");
        foreach (var (path, content) in files)
            fs.WriteAllText(path, content);
        return fs;
    }

    [Fact]
    public void CreateFile_RecordsWithUndo()
    {
        var fs = new JournalingFileSystem(new InMemoryFileSystem());
        fs.CreateFile("/new.txt");

        Assert.Single(fs.Journal.Entries);
        Assert.Contains("Создан файл", fs.Journal.Entries[0].Title);
        Assert.True(fs.Journal.CanUndoLast);
    }

    [Fact]
    public void CreateFile_Undo_RemovesFile()
    {
        var fs = new JournalingFileSystem(new InMemoryFileSystem());
        fs.CreateFile("/new.txt");
        Assert.True(((IFileSystem)fs).Exists("/new.txt"));

        fs.Journal.UndoLast();

        Assert.False(((IFileSystem)fs).Exists("/new.txt"));
    }

    [Fact]
    public void CreateDirectory_RecordsWithUndo()
    {
        var fs = new JournalingFileSystem(new InMemoryFileSystem());
        fs.CreateDirectory("/dir/sub");

        Assert.Single(fs.Journal.Entries);
        Assert.Contains("Создан каталог", fs.Journal.Entries[0].Title);
    }

    [Fact]
    public void DeleteFile_RecordsWithUndo_RestoresContent()
    {
        var inner = SeedFiles(("/file.txt", "content"));
        var fs = new JournalingFileSystem(inner);

        fs.DeleteFile("/file.txt");
        Assert.False(inner.Exists("/file.txt"));

        fs.Journal.UndoLast();
        Assert.True(inner.Exists("/file.txt"));
        Assert.Equal("content", inner.ReadAllText("/file.txt"));
    }

    [Fact]
    public void Move_RecordsWithUndo_ReversesMove()
    {
        var inner = SeedFiles(("/a.txt", "data"));
        var fs = new JournalingFileSystem(inner);

        fs.Move("/a.txt", "/b.txt");
        Assert.True(inner.Exists("/b.txt"));
        Assert.False(inner.Exists("/a.txt"));

        fs.Journal.UndoLast();
        Assert.True(inner.Exists("/a.txt"));
        Assert.False(inner.Exists("/b.txt"));
    }

    [Fact]
    public void CopyFile_RecordsWithUndo_RemovesCopy()
    {
        var inner = SeedFiles(("/src.txt", "data"));
        var fs = new JournalingFileSystem(inner);

        fs.CopyFile("/src.txt", "/copy.txt", false);
        Assert.True(inner.Exists("/copy.txt"));

        fs.Journal.UndoLast();
        Assert.False(inner.Exists("/copy.txt"));
        Assert.True(inner.Exists("/src.txt"));
    }

    [Fact]
    public void DeleteDirectory_RecordsWithoutUndo()
    {
        var inner = new InMemoryFileSystem();
        inner.CreateDirectory("/dir/sub");
        var fs = new JournalingFileSystem(inner);

        fs.DeleteDirectory("/dir/sub");

        Assert.Single(fs.Journal.Entries);
        Assert.False(fs.Journal.CanUndoLast);
    }

    [Fact]
    public void SharedJournal_AcrossMultipleFileSystems()
    {
        var journal = new OperationJournal();
        var fs1 = new JournalingFileSystem(new InMemoryFileSystem(), journal);
        var fs2 = new JournalingFileSystem(new InMemoryFileSystem(), journal);

        fs1.CreateFile("/file1.txt");
        fs2.CreateFile("/file2.txt");

        Assert.Equal(2, journal.Entries.Count);
    }

    [Fact]
    public void ReadOperations_NotRecorded()
    {
        var inner = SeedFiles(("/file.txt", "data"));
        var fs = new JournalingFileSystem(inner);

        fs.ReadAllText("/file.txt");
        fs.ReadAllBytes("/file.txt");
        fs.ListDirectory("/", new DirectoryListOptions());
        fs.Exists("/file.txt");

        Assert.Empty(fs.Journal.Entries);
    }

    [Fact]
    public void CreateFile_ReturnsFalse_NoRecord()
    {
        var inner = SeedFiles(("/exists.txt", "data"));
        var fs = new JournalingFileSystem(inner);

        var result = fs.CreateFile("/exists.txt");

        Assert.False(result);
        Assert.Empty(fs.Journal.Entries);
    }
}