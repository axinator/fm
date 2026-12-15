using System.Diagnostics;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// PERF-02 «Бюджеты производительности» и PERF-03 «Отменяемое перечисление»:
/// бюджеты из PerfBudget проверяются на InMemoryFileSystem и реальном каталоге.
/// </summary>
[Trait("Category", "Perf")]
public sealed class PerfBudgetTests
{
    private static InMemoryFileSystem SeedBigDirectory(string dir, int fileCount)
    {
        var fs = new InMemoryFileSystem();
        fs.SeedDirectory(dir);
        for (var i = 0; i < fileCount; i++)
            fs.SeedFile($"{dir}/file{i:D6}.txt", "x");
        return fs;
    }

    [Fact]
    public void ListDirectory_100kFiles_WithinFullListBudget()
    {
        var fs = SeedBigDirectory("/big", 100_000);
        var sw = Stopwatch.StartNew();
        var entries = fs.ListDirectory("/big", new DirectoryListOptions(ShowHidden: false));
        sw.Stop();
        Assert.Equal(100_000, entries.Count);
        Assert.True(sw.ElapsedMilliseconds < PerfBudget.FullListMs,
            $"Список 100 000 файлов: {sw.ElapsedMilliseconds} мс > бюджета {PerfBudget.FullListMs} мс");
    }

    [Fact]
    public void SearchByName_100kFiles_WithinBudget()
    {
        var fs = SeedBigDirectory("/big", 100_000);
        var search = new AdvancedSearchService(fs);
        var options = new AdvancedSearchOptions
        {
            Mask = "file000001.txt",
            Subdirectories = true,
        };
        var sw = Stopwatch.StartNew();
        var result = search.Search("/big", options);
        sw.Stop();
        Assert.Single(result.Hits);
        Assert.True(sw.ElapsedMilliseconds < PerfBudget.FullListMs,
            $"Поиск по 100 000 файлов: {sw.ElapsedMilliseconds} мс > бюджета {PerfBudget.FullListMs} мс");
    }

    [Fact]
    public void SearchByName_PreCancelledToken_ThrowsPromptly()
    {
        var fs = SeedBigDirectory("/big", 1000);
        var search = new AdvancedSearchService(fs);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var sw = Stopwatch.StartNew();
        Assert.Throws<OperationCanceledException>(() =>
            search.Search("/big", new AdvancedSearchOptions { Mask = "*.txt", Subdirectories = true }, cancellationToken: cts.Token));
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < PerfBudget.CancelLatencyMs,
            $"Отмена: {sw.ElapsedMilliseconds} мс > бюджета {PerfBudget.CancelLatencyMs} мс");
    }

    [Fact]
    public void IndexBuild_ThenFind_WithinIndexBudget()
    {
        // DirectoryIndex работает через реальный System.IO — используем временный каталог
        var root = Path.Combine(Path.GetTempPath(), "fifm-perf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            for (var i = 0; i < 5000; i++)
                File.WriteAllText(Path.Combine(root, $"file{i:D6}.txt"), "x");

            var index = new DirectoryIndex(new RealFileSystem());
            var sw = Stopwatch.StartNew();
            index.Build(root);
            var buildMs = sw.ElapsedMilliseconds;
            Assert.Equal(5000, index.Count);

            sw.Restart();
            var found = index.FindByName("file004242.txt");
            sw.Stop();

            Assert.Single(found);
            Assert.True(sw.ElapsedMilliseconds < PerfBudget.IndexSearchMs,
                $"Поиск по индексу: {sw.ElapsedMilliseconds} мс > бюджета {PerfBudget.IndexSearchMs} мс (build {buildMs} мс)");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
