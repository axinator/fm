using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты временной панели (PNL-12).</summary>
public sealed class TimelineServiceTests : IDisposable
{
    private readonly IFileSystem _fs = new RealFileSystem();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fifm-timeline-" + Guid.NewGuid().ToString("N"));

    public TimelineServiceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string MakeFile(string name, DateTime modified)
    {
        var path = Path.Combine(_dir, name);
        _fs.WriteAllBytes(path, new byte[10]);
        File.SetLastWriteTime(path, modified);
        return path;
    }

    [Fact]
    public void Build_EmptyDirectory_AllPeriodsZero()
    {
        var service = new TimelineService(_fs);
        var periods = service.Build(_dir, periods: 3);
        Assert.Equal(3, periods.Count);
        Assert.All(periods, p => Assert.Equal(0, p.FileCount));
    }

    [Fact]
    public void Build_CountsFilesInCurrentMonth()
    {
        var now = DateTime.Now;
        MakeFile("a.txt", now);
        MakeFile("b.txt", now.AddMonths(-1));
        var service = new TimelineService(_fs);
        var periods = service.Build(_dir, periods: 2);
        Assert.Equal(2, periods.Count);
        Assert.Equal(1, periods[0].FileCount); // месяц назад
        Assert.Equal(1, periods[1].FileCount); // текущий
        Assert.Equal(10, periods[1].TotalBytes); // размер одного файла из ListDirectory
    }

    [Fact]
    public void Build_IgnoresDirectoriesAndOldFiles()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "подкаталог"));
        MakeFile("старый.txt", DateTime.Now.AddMonths(-13));
        var service = new TimelineService(_fs);
        var periods = service.Build(_dir, periods: 12);
        Assert.Equal(0, periods.Sum(p => p.FileCount));
    }

    [Fact]
    public void Build_LabelsAreFormatted()
    {
        var service = new TimelineService(_fs);
        var periods = service.Build(_dir, periods: 1);
        var now = DateTime.Now;
        Assert.Equal($"{now.Year:D4}-{now.Month:D2}", periods[0].Label);
    }

    [Fact]
    public void Build_PeriodsClampedToMax()
    {
        var service = new TimelineService(_fs);
        var periods = service.Build(_dir, periods: 10_000);
        Assert.Equal(TimelineService.MaxPeriods, periods.Count);
    }

    [Fact]
    public void Build_InvalidArgs_Throw()
    {
        var service = new TimelineService(_fs);
        Assert.Throws<ArgumentNullException>(() => service.Build(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => service.Build(_dir, periods: 0));
    }

    [Fact]
    public void Build_MissingDirectory_Throws()
    {
        var service = new TimelineService(_fs);
        Assert.Throws<DirectoryNotFoundException>(() => service.Build(Path.Combine(_dir, "нет")) );
    }
}