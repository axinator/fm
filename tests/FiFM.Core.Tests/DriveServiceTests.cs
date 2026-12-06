using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты списка дисков и переключения дисков (Ctrl+PgUp/PgDn).</summary>
public class DriveServiceTests
{
    private static bool IsWin => OperatingSystem.IsWindows();

    /// <summary>Пути «дисков» для тестов, зависящие от ОС.</summary>
    private static string DrivePath(int index) => IsWin
        ? $"{(char)('C' + index)}:\\"
        : index == 0 ? "/" : $"/mnt/data{index}";

    /// <summary>Подменяемый поставщик дисков для юнит-тестов.</summary>
    private sealed class FakeDrives : IDriveProvider
    {
        public IReadOnlyList<DriveItem> Drives { get; } =
        [
            new(DrivePath(0), "Система", 100),
            new(DrivePath(1), "Данные", 200),
            new(DrivePath(2), "Архив", 300),
        ];

        public IReadOnlyList<DriveItem> GetDrives() => Drives;
    }

    private static DriveService Service() => new(new FakeDrives());

    [Fact]
    public void GetDrives_ReturnsProviderList()
    {
        Assert.Equal(3, Service().GetDrives().Count);
    }

    [Fact]
    public void FindDriveIndex_FindsContainingDrive()
    {
        var drives = Service().GetDrives();
        var inside = IsWin ? DrivePath(1) + "projects\\file.txt" : DrivePath(1) + "/projects/file.txt";

        Assert.Equal(1, DriveService.FindDriveIndex(inside, drives));
    }

    [Fact]
    public void FindDriveIndex_UnknownPath_ReturnsMinusOne()
    {
        if (!IsWin) return; // На Unix корень «/» у всех абсолютных путей — «чужого» диска не получить
        var drives = Service().GetDrives();

        Assert.Equal(-1, DriveService.FindDriveIndex("Z:\\x", drives));
    }

    [Fact]
    public void NextDrive_CyclesForward()
    {
        var drives = Service().GetDrives();

        Assert.Equal(DrivePath(1), DriveService.NextDrive(DrivePath(0), drives, 1));
        Assert.Equal(DrivePath(2), DriveService.NextDrive(DrivePath(1), drives, 1));
        // С последнего — по кругу на первый
        Assert.Equal(DrivePath(0), DriveService.NextDrive(DrivePath(2), drives, 1));
    }

    [Fact]
    public void NextDrive_CyclesBackward()
    {
        var drives = Service().GetDrives();

        Assert.Equal(DrivePath(2), DriveService.NextDrive(DrivePath(0), drives, -1));
        Assert.Equal(DrivePath(0), DriveService.NextDrive(DrivePath(1), drives, -1));
    }

    [Fact]
    public void NextDrive_UnknownCurrentPath_GoesToFirst()
    {
        if (!IsWin) return; // См. комментарий выше: на Unix все пути имеют общий корень «/»
        var drives = Service().GetDrives();

        Assert.Equal(DrivePath(0), DriveService.NextDrive("Z:\\x", drives, 1));
    }

    [Fact]
    public void NextDrive_EmptyList_ReturnsNull()
    {
        var service = new DriveService(new EmptyDrives());

        Assert.Null(DriveService.NextDrive(DrivePath(0), service.GetDrives(), 1));
    }

    /// <summary>Пустой поставщик (нет съёмных дисков).</summary>
    private sealed class EmptyDrives : IDriveProvider
    {
        public IReadOnlyList<DriveItem> GetDrives() => [];
    }
}
