using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты поиска файлов (Alt+F7).</summary>
public class SearchServiceTests : TempDirFixture
{
    private readonly SearchService _search = new(new RealFileSystem());

    [Fact]
    public void FindsFileByMask_InRoot()
    {
        MakeFile("report.txt");
        MakeFile("notes.md");

        var result = _search.Search(Root, new SearchOptions { Mask = "*.txt" });

        Assert.Empty(result.Errors);
        Assert.Single(result.Hits);
        Assert.EndsWith("report.txt", result.Hits[0].FullPath);
    }

    [Fact]
    public void SearchesSubdirectories_WhenEnabled()
    {
        var sub = MakeDir("sub");
        File.WriteAllText(Path.Combine(sub, "deep.txt"), "x");

        var result = _search.Search(Root, new SearchOptions { Mask = "*.txt", Subdirectories = true });

        Assert.Single(result.Hits);
        Assert.Equal(sub, result.Hits[0].Directory);
    }

    [Fact]
    public void SkipsSubdirectories_WhenDisabled()
    {
        var sub = MakeDir("sub");
        File.WriteAllText(Path.Combine(sub, "deep.txt"), "x");

        var result = _search.Search(Root, new SearchOptions { Mask = "*.txt", Subdirectories = false });

        Assert.Empty(result.Hits);
    }

    [Fact]
    public void FiltersByMinSize()
    {
        MakeFile("small.txt", "abc");                    // 3 байта
        MakeFile("big.txt", new string('x', 1000));      // 1000 байт

        var result = _search.Search(Root, new SearchOptions { Mask = "*.txt", MinSize = 100 });

        Assert.Single(result.Hits);
        Assert.EndsWith("big.txt", result.Hits[0].FullPath);
    }

    [Fact]
    public void FindsDirectories()
    {
        MakeDir("projects");
        MakeFile("dummy.txt");

        var result = _search.Search(Root, new SearchOptions { Mask = "*" });

        Assert.Contains(result.Hits, h => h.Entry.IsDirectory && h.Entry.Name == "projects");
    }

    [Fact]
    public void Cancellation_StopsSearch()
    {
        MakeFile("a.txt");
        using var cts = new CancellationTokenSource();
        var cancelled = false;

        var result = _search.Search(Root, new SearchOptions { Mask = "*", Subdirectories = true },
            onProgress: _ => { cts.Cancel(); cancelled = true; },
            cancellationToken: cts.Token);

        Assert.True(cancelled);
        // Поиск прерван — результатов может не быть, но исключений не возникло
        Assert.NotNull(result.Hits);
    }

    [Fact]
    public void MissingRoot_ReturnsErrorWithoutThrowing()
    {
        var result = _search.Search(Path.Combine(Root, "no-such-dir"), new SearchOptions());

        Assert.Empty(result.Hits);
        Assert.NotEmpty(result.Errors);
    }
}
