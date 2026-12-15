using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты сравнения каталогов, построения и выполнения плана синхронизации (этап 9).
/// </summary>
public class SyncTests : TempDirFixture
{
    private static SyncDiffItem Item(
        string rel, SyncItemState state, bool isDir = false,
        long lSize = 0, long rSize = 0, DateTime? lMod = null, DateTime? rMod = null)
        => new()
        {
            RelativePath = rel,
            IsDirectory = isDir,
            State = state,
            LeftSize = lSize,
            RightSize = rSize,
            LeftModified = lMod ?? default,
            RightModified = rMod ?? default,
        };

    // ─── DirectoryComparator ────────────────────────────────────────────

    [Fact]
    public void Compare_IdenticalFiles_AreIdentical()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "a.txt"), "hello");
        MakeFile(Path.Combine("right", "a.txt"), "hello");
        // синхронизируем время, чтобы не зависеть от гранулярности ФС
        File.SetLastWriteTime(Path.Combine(right, "a.txt"), File.GetLastWriteTime(Path.Combine(left, "a.txt")));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        var item = Assert.Single(items);
        Assert.Equal("a.txt", item.RelativePath);
        Assert.Equal(SyncItemState.Identical, item.State);
    }

    [Fact]
    public void Compare_OnlyLeftAndOnlyRight()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "only-left.txt"));
        MakeFile(Path.Combine("right", "only-right.txt"));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        Assert.Equal(2, items.Count);
        Assert.Equal(SyncItemState.OnlyLeft, items.Single(i => i.RelativePath == "only-left.txt").State);
        Assert.Equal(SyncItemState.OnlyRight, items.Single(i => i.RelativePath == "only-right.txt").State);
    }

    [Fact]
    public void Compare_DifferentSize_Differs()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "a.txt"), "short");
        MakeFile(Path.Combine("right", "a.txt"), "much longer content");

        var items = new DirectoryComparator(Fs).Compare(left, right);

        Assert.Equal(SyncItemState.Differs, Assert.Single(items).State);
    }

    [Fact]
    public void Compare_TimeWithinTolerance_IsIdentical_OutsideTolerance_Differs()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        var leftFile = MakeFile(Path.Combine("left", "a.txt"), "same");
        var rightFile = MakeFile(Path.Combine("right", "a.txt"), "same");

        var t = new DateTime(2024, 1, 1, 12, 0, 0);
        File.SetLastWriteTime(leftFile, t);
        File.SetLastWriteTime(rightFile, t.AddSeconds(1)); // в допуске (2 с)

        var comparator = new DirectoryComparator(Fs);
        Assert.Equal(SyncItemState.Identical,
            Assert.Single(comparator.Compare(left, right, new SyncCompareOptions(TimeToleranceSeconds: 2))).State);

        File.SetLastWriteTime(rightFile, t.AddSeconds(10)); // вне допуска
        Assert.Equal(SyncItemState.Differs,
            Assert.Single(comparator.Compare(left, right, new SyncCompareOptions(TimeToleranceSeconds: 2))).State);
    }

    [Fact]
    public void Compare_ContentMode_DetectsSameSizeDifferentContent()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        var leftFile = MakeFile(Path.Combine("left", "a.txt"), "AAAA");
        var rightFile = MakeFile(Path.Combine("right", "a.txt"), "BBBB");
        File.SetLastWriteTime(rightFile, File.GetLastWriteTime(leftFile));

        var comparator = new DirectoryComparator(Fs);

        // без сравнения содержимого — идентичны (размер и время совпадают)
        Assert.Equal(SyncItemState.Identical,
            Assert.Single(comparator.Compare(left, right)).State);

        // с сравнением содержимого — отличаются
        Assert.Equal(SyncItemState.Differs,
            Assert.Single(comparator.Compare(left, right, new SyncCompareOptions(CompareContent: true))).State);
    }

    /// <summary>SYNC-02: при сравнении по содержимому идентичное содержимое с другим временем = Identical.</summary>
    [Fact]
    public void Compare_ContentMode_IgnoresTimeDifferenceForSameContent()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        var leftFile = MakeFile(Path.Combine("left", "a.txt"), "AAAA");
        var rightFile = MakeFile(Path.Combine("right", "a.txt"), "AAAA");
        File.SetLastWriteTime(rightFile, File.GetLastWriteTime(leftFile).AddHours(5));

        var comparator = new DirectoryComparator(Fs);

        // без сравнения содержимого — время вне допуска → отличаются
        Assert.Equal(SyncItemState.Differs,
            Assert.Single(comparator.Compare(left, right)).State);

        // с сравнением содержимого — время игнорируется, содержимое идентично
        Assert.Equal(SyncItemState.Identical,
            Assert.Single(comparator.Compare(left, right, new SyncCompareOptions(CompareContent: true))).State);
    }

    /// <summary>SYNC-02: потоковое сравнение файлов больше чанка 64 КБ (одинаковая длина, расхождение в конце).</summary>
    [Fact]
    public void Compare_ContentMode_LargeFiles_StreamedComparison()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        // Одинаковая длина, но последний символ differs — сравниваются только потоково
        var content = new string('x', 200 * 1024);
        var other = new string('x', 200 * 1024 - 1) + 'y';
        File.WriteAllText(Path.Combine(left, "big.txt"), content);
        File.WriteAllText(Path.Combine(right, "big.txt"), other);
        var leftFile = MakeFile(Path.Combine("left", "big.txt"), content);
        var rightFile = MakeFile(Path.Combine("right", "big.txt"), other);
        File.SetLastWriteTime(rightFile, File.GetLastWriteTime(leftFile));

        var comparator = new DirectoryComparator(Fs);

        Assert.Equal(SyncItemState.Differs,
            Assert.Single(comparator.Compare(left, right, new SyncCompareOptions(CompareContent: true))).State);
    }

    [Fact]
    public void Compare_RecursesIntoSubdirectories()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        Directory.CreateDirectory(Path.Combine(left, "sub"));
        Directory.CreateDirectory(Path.Combine(right, "sub"));
        MakeFile(Path.Combine("left", "sub", "same.txt"), "x");
        MakeFile(Path.Combine("right", "sub", "same.txt"), "x");
        MakeFile(Path.Combine("left", "sub", "only-left.txt"));
        File.SetLastWriteTime(Path.Combine(right, "sub", "same.txt"),
            File.GetLastWriteTime(Path.Combine(left, "sub", "same.txt")));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        Assert.Equal("sub/same.txt", items.Single(i => i.State == SyncItemState.Identical).RelativePath);
        Assert.Equal(SyncItemState.OnlyLeft,
            items.Single(i => i.RelativePath == "sub/only-left.txt").State);
    }

    [Fact]
    public void Compare_EmptyDirectoryOnOneSide_IsSingleEntry()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        Directory.CreateDirectory(Path.Combine(left, "emptydir"));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        var item = Assert.Single(items);
        Assert.Equal("emptydir", item.RelativePath);
        Assert.True(item.IsDirectory);
        Assert.Equal(SyncItemState.OnlyLeft, item.State);
    }

    [Fact]
    public void Compare_FilterMask_IgnoresNonMatchingFiles()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "a.txt"));
        MakeFile(Path.Combine("left", "b.log")); // не под маской *.txt

        var items = new DirectoryComparator(Fs).Compare(left, right, new SyncCompareOptions(FilterMask: "*.txt"));

        var item = Assert.Single(items);
        Assert.Equal("a.txt", item.RelativePath);
    }

    [Fact]
    public void Compare_FileVersusDirectory_IsDiffers()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "item"));
        Directory.CreateDirectory(Path.Combine(right, "item"));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        var item = Assert.Single(items);
        Assert.Equal(SyncItemState.Differs, item.State);
    }

    // ─── FileSyncPlanner ────────────────────────────────────────────────

    [Fact]
    public void Plan_LeftToRight_CopiesOnlyLeftAndDiffers_SkipsRest()
    {
        var items = new[]
        {
            Item("a.txt", SyncItemState.OnlyLeft),
            Item("b.txt", SyncItemState.OnlyRight),
            Item("c.txt", SyncItemState.Differs),
            Item("d.txt", SyncItemState.Identical),
        };

        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);

        Assert.Equal(
            new[]
            {
                new SyncPlanEntry(items[0], SyncAction.CopyLeftToRight),
                new SyncPlanEntry(items[2], SyncAction.CopyLeftToRight),
            },
            plan);
    }

    [Fact]
    public void Plan_RightToLeft_MirrorOfLeftToRight()
    {
        var items = new[]
        {
            Item("a.txt", SyncItemState.OnlyLeft),
            Item("b.txt", SyncItemState.OnlyRight),
            Item("c.txt", SyncItemState.Differs),
            Item("d.txt", SyncItemState.Identical),
        };

        var plan = FileSyncPlanner.Plan(items, SyncDirection.RightToLeft);

        Assert.Equal(
            new[]
            {
                new SyncPlanEntry(items[1], SyncAction.CopyRightToLeft),
                new SyncPlanEntry(items[2], SyncAction.CopyRightToLeft),
            },
            plan);
    }

    [Fact]
    public void Plan_Both_EachSideGoesToTheOther()
    {
        var items = new[]
        {
            Item("a.txt", SyncItemState.OnlyLeft),
            Item("b.txt", SyncItemState.OnlyRight),
        };

        var plan = FileSyncPlanner.Plan(items, SyncDirection.Both);

        Assert.Equal(SyncAction.CopyLeftToRight, plan[0].Action);
        Assert.Equal(SyncAction.CopyRightToLeft, plan[1].Action);
    }

    [Fact]
    public void Plan_Both_DiffersNewerWins_TieGoesLeft()
    {
        var t = new DateTime(2024, 1, 1);
        var rightNewer = Item("c.txt", SyncItemState.Differs, lMod: t, rMod: t.AddHours(1));
        var leftNewer = Item("d.txt", SyncItemState.Differs, lMod: t.AddHours(1), rMod: t);
        var tie = Item("e.txt", SyncItemState.Differs, lMod: t, rMod: t);

        var plan = FileSyncPlanner.Plan(new[] { rightNewer, leftNewer, tie }, SyncDirection.Both);

        Assert.Equal(SyncAction.CopyRightToLeft, plan.Single(p => p.Item == rightNewer).Action);
        Assert.Equal(SyncAction.CopyLeftToRight, plan.Single(p => p.Item == leftNewer).Action);
        Assert.Equal(SyncAction.CopyLeftToRight, plan.Single(p => p.Item == tie).Action);
    }

    // ─── FileSyncExecutor ───────────────────────────────────────────────

    [Fact]
    public void Execute_CopiesFilesAndCreatesDirectories()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        Directory.CreateDirectory(Path.Combine(left, "sub"));
        MakeFile(Path.Combine("left", "a.txt"), "content");
        MakeFile(Path.Combine("left", "sub", "b.txt"), "nested");

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.Equal(3, result.ProcessedCount); // a.txt + каталог sub + sub/b.txt
        Assert.Equal("content", File.ReadAllText(Path.Combine(right, "a.txt")));
        Assert.Equal("nested", File.ReadAllText(Path.Combine(right, "sub", "b.txt")));
    }

    [Fact]
    public void Execute_OverwritesExistingFile()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        var leftFile = MakeFile(Path.Combine("left", "a.txt"), "new");
        var rightFile = MakeFile(Path.Combine("right", "a.txt"), "old");
        // левый файл новее — иначе (равный размер + время в допуске) считается идентичным
        File.SetLastWriteTime(leftFile, DateTime.Now);
        File.SetLastWriteTime(rightFile, DateTime.Now.AddDays(-1));

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.Equal("new", File.ReadAllText(Path.Combine(right, "a.txt")));
    }

    [Fact]
    public void Execute_RightToLeft_CopiesIntoLeft()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("right", "a.txt"), "from-right");

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.RightToLeft);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.Equal("from-right", File.ReadAllText(Path.Combine(left, "a.txt")));
    }

    [Fact]
    public void Execute_MissingSource_ReportsError()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        var file = MakeFile(Path.Combine("left", "a.txt"));

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);

        File.Delete(file); // источник исчез до выполнения
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
        Assert.Contains("a.txt", result.Errors[0]);
    }

    [Fact]
    public void Execute_CreatesEmptyDirectories()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        Directory.CreateDirectory(Path.Combine(left, "emptydir"));

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.True(Directory.Exists(Path.Combine(right, "emptydir")));
    }

    // ─── Зеркало (SYNC-01) ─────────────────────────────────────────────────

    /// <summary>Зеркало слева направо: лишние справа удаляются, остальное копируется.</summary>
    [Fact]
    public void Plan_MirrorLeftToRight_DeletesOnlyRight_CopiesRest()
    {
        var items = new[]
        {
            Item("a.txt", SyncItemState.OnlyLeft),
            Item("b.txt", SyncItemState.OnlyRight),
            Item("c.txt", SyncItemState.Differs),
            Item("d.txt", SyncItemState.Identical),
        };

        var plan = FileSyncPlanner.Plan(items, SyncDirection.MirrorLeftToRight);

        Assert.Equal(
            new[]
            {
                new SyncPlanEntry(items[0], SyncAction.CopyLeftToRight),
                new SyncPlanEntry(items[1], SyncAction.DeleteFromRight),
                new SyncPlanEntry(items[2], SyncAction.CopyLeftToRight),
            },
            plan);
    }

    /// <summary>Зеркало справа налево: лишние слева удаляются.</summary>
    [Fact]
    public void Plan_MirrorRightToLeft_DeletesOnlyLeft_CopiesRest()
    {
        var items = new[]
        {
            Item("a.txt", SyncItemState.OnlyLeft),
            Item("b.txt", SyncItemState.OnlyRight),
        };

        var plan = FileSyncPlanner.Plan(items, SyncDirection.MirrorRightToLeft);

        Assert.Equal(
            new[]
            {
                new SyncPlanEntry(items[0], SyncAction.DeleteFromLeft),
                new SyncPlanEntry(items[1], SyncAction.CopyRightToLeft),
            },
            plan);
    }

    /// <summary>Односторонний каталог даёт запись самого каталога и его детей.</summary>
    [Fact]
    public void Comparator_OneSidedNonEmptyDirectory_HasDirectoryEntryAndChildren()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "sub", "a.txt"));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        Assert.Contains(items, i => i.RelativePath == "sub" && i.IsDirectory
            && i.State == SyncItemState.OnlyLeft);
        Assert.Contains(items, i => i.RelativePath == "sub/a.txt"
            && i.State == SyncItemState.OnlyLeft);
    }

    /// <summary>Дети одностороннего ПРАВОГО каталога наследуют OnlyRight
    /// (регрессия инверсии состояния при рекурсии).</summary>
    [Fact]
    public void Comparator_OnlyRightDirectory_ChildrenInheritOnlyRight()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("right", "sub", "a.txt"));

        var items = new DirectoryComparator(Fs).Compare(left, right);

        Assert.Contains(items, i => i.RelativePath == "sub" && i.State == SyncItemState.OnlyRight);
        Assert.Contains(items, i => i.RelativePath == "sub/a.txt" && i.State == SyncItemState.OnlyRight);
    }

    /// <summary>Копирование справа налево переносит односторонний каталог с детьми.</summary>
    [Fact]
    public void Execute_RightToLeft_CopiesOnlyRightDirectoryWithChildren()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("right", "sub", "a.txt"), "from-right");

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.RightToLeft);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded, string.Join("|", result.Errors));
        Assert.True(File.Exists(Path.Combine(left, "sub", "a.txt")));
        Assert.Equal("from-right", File.ReadAllText(Path.Combine(left, "sub", "a.txt")));
    }

    /// <summary>Зеркало выполняет удаление лишних файлов и каталогов приёмника.</summary>
    [Fact]
    public void Execute_Mirror_DeletesExtraFilesAndDirectories()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "keep.txt"), "left");
        MakeFile(Path.Combine("right", "extra.txt"), "right");
        MakeFile(Path.Combine("right", "extra-dir", "inner.txt"), "right");

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.MirrorLeftToRight);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.False(File.Exists(Path.Combine(right, "extra.txt")));
        Assert.False(Directory.Exists(Path.Combine(right, "extra-dir")));
        Assert.True(File.Exists(Path.Combine(right, "keep.txt")));
    }

    /// <summary>Дети удалённого каталога уже удалены рекурсией — пропускаются молча.</summary>
    [Fact]
    public void Execute_Mirror_ToleratesAlreadyDeletedChildren()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("right", "sub", "a.txt"), "right");

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.MirrorLeftToRight);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.Empty(result.Errors);
        Assert.False(Directory.Exists(Path.Combine(right, "sub")));
    }

    /// <summary>Зеркало справа налево удаляет лишние файлы слева.</summary>
    [Fact]
    public void Execute_MirrorRightToLeft_DeletesExtraLeftFiles()
    {
        var left = MakeDir("left");
        var right = MakeDir("right");
        MakeFile(Path.Combine("left", "extra.txt"), "left");
        MakeFile(Path.Combine("right", "keep.txt"), "right");

        var items = new DirectoryComparator(Fs).Compare(left, right);
        var plan = FileSyncPlanner.Plan(items, SyncDirection.MirrorRightToLeft);
        var result = new FileSyncExecutor(Fs).Execute(left, right, plan);

        Assert.True(result.Succeeded);
        Assert.False(File.Exists(Path.Combine(left, "extra.txt")));
        Assert.True(File.Exists(Path.Combine(left, "keep.txt")));
    }
}