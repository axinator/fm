using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты SYNC-04: синхронизация каталогов на разных файловых системах —
/// компаратор и исполнитель обслуживают каждую сторону своей ФС
/// (модель «локальная ↔ удалённая»: две in-memory ФС как независимые серверы).
/// </summary>
public class SyncTwoFsTests
{
    /// <summary>Создаёт пару независимых in-memory ФС с каталогами /left и /right.</summary>
    private static (InMemoryFileSystem Left, InMemoryFileSystem Right) MakePair()
    {
        var left = new InMemoryFileSystem();
        var right = new InMemoryFileSystem();
        left.SeedDirectory("/left");
        right.SeedDirectory("/right");
        return (left, right);
    }

    /// <summary>Компаратор сравнивает стороны каждой своей ФС.</summary>
    [Fact]
    public void Compare_TwoFileSystems_UsesOwnFsPerSide()
    {
        var (left, right) = MakePair();
        left.SeedFile("/left/only-left.txt", "l");
        right.SeedFile("/right/only-right.txt", "r");

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");

        Assert.Equal(2, items.Count);
        Assert.Equal(SyncItemState.OnlyLeft,
            items.Single(i => i.RelativePath == "only-left.txt").State);
        Assert.Equal(SyncItemState.OnlyRight,
            items.Single(i => i.RelativePath == "only-right.txt").State);
    }

    /// <summary>Одинаковое содержимое на разных ФС считается идентичным (сравнение по содержимому).</summary>
    [Fact]
    public void Compare_TwoFileSystems_IdenticalContent_IsIdentical()
    {
        var (left, right) = MakePair();
        left.SeedFile("/left/a.txt", "same");
        right.SeedFile("/right/a.txt", "same");
        // Время на разных ФС может расходиться — сравнение по содержимому
        var items = new DirectoryComparator(left, right)
            .Compare("/left", "/right", new SyncCompareOptions(CompareContent: true));

        Assert.Equal(SyncItemState.Identical,
            items.Single(i => i.RelativePath == "a.txt").State);
    }

    /// <summary>Исполнитель копирует файл из ФС источника в ФС приёмника.</summary>
    [Fact]
    public void Execute_TwoFileSystems_CopiesAcrossFileSystems()
    {
        var (left, right) = MakePair();
        left.SeedFile("/left/a.txt", "content-from-left");
        left.SeedDirectory("/left/sub");
        left.SeedFile("/left/sub/b.txt", "nested");

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");
        var plan = FileSyncPlanner.Plan(items, SyncDirection.LeftToRight);
        var result = new FileSyncExecutor(left, right).Execute("/left", "/right", plan);

        Assert.True(result.Succeeded, string.Join("|", result.Errors));
        var copied = right.ReadAllBytes("/right/a.txt");
        Assert.Equal("content-from-left", System.Text.Encoding.UTF8.GetString(copied));
        Assert.True(right.Exists("/right/sub/b.txt"));
    }

    /// <summary>Зеркало на разных ФС удаляет лишнее в ФС приёмника.</summary>
    [Fact]
    public void Execute_TwoFileSystems_Mirror_DeletesOnTargetFs()
    {
        var (left, right) = MakePair();
        left.SeedFile("/left/keep.txt", "l");
        right.SeedFile("/right/extra.txt", "r");
        right.SeedDirectory("/right/extra-dir");
        right.SeedFile("/right/extra-dir/inner.txt", "r");

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");
        var plan = FileSyncPlanner.Plan(items, SyncDirection.MirrorLeftToRight);
        var result = new FileSyncExecutor(left, right).Execute("/left", "/right", plan);

        Assert.True(result.Succeeded, string.Join("|", result.Errors));
        Assert.False(right.Exists("/right/extra.txt"));
        Assert.False(right.Exists("/right/extra-dir"));
        Assert.True(right.Exists("/right/keep.txt"));
    }

    /// <summary>Рекурсия по одностороннему каталогу на своей ФС: дети наследуют состояние.</summary>
    [Fact]
    public void Compare_TwoFileSystems_OneSidedDirectory_ChildrenInheritState()
    {
        var (left, right) = MakePair();
        right.SeedDirectory("/right/sub");
        right.SeedFile("/right/sub/a.txt", "r");
        right.SeedDirectory("/right/sub/deep");
        right.SeedFile("/right/sub/deep/b.txt", "r");

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");

        Assert.Contains(items, i => i.RelativePath == "sub" && i.State == SyncItemState.OnlyRight);
        Assert.Contains(items, i => i.RelativePath == "sub/a.txt" && i.State == SyncItemState.OnlyRight);
        Assert.Contains(items, i => i.RelativePath == "sub/deep/b.txt" && i.State == SyncItemState.OnlyRight);
    }

    /// <summary>Обратное направление: правая ФС → левая.</summary>
    [Fact]
    public void Execute_TwoFileSystems_RightToLeft_CopiesIntoLeftFs()
    {
        var (left, right) = MakePair();
        right.SeedFile("/right/a.txt", "from-right");

        var items = new DirectoryComparator(left, right).Compare("/left", "/right");
        var plan = FileSyncPlanner.Plan(items, SyncDirection.RightToLeft);
        var result = new FileSyncExecutor(left, right).Execute("/left", "/right", plan);

        Assert.True(result.Succeeded, string.Join("|", result.Errors));
        Assert.Equal("from-right",
            System.Text.Encoding.UTF8.GetString(left.ReadAllBytes("/left/a.txt")));
    }
}