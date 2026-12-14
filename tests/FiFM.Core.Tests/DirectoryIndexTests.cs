using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// SRCH-03: тесты кэширующего индекса каталогов.
/// </summary>
public class DirectoryIndexTests : TempDirFixture
{
    private DirectoryIndex MakeIndex() => new(Fs);

    [Fact]
    public void Build_StoresAllEntries()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "x");
        MakeFile(Path.Combine(dir, "b.log"), "x");

        var index = MakeIndex();
        index.Build(dir);

        Assert.Equal(2, index.Count);
        Assert.True(index.IsIndexed(dir));
    }

    [Fact]
    public void FindByName_Mask_FindsMatchingFiles()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "x");
        MakeFile(Path.Combine(dir, "b.log"), "x");
        MakeFile(Path.Combine(dir, "c.txt"), "x");

        var index = MakeIndex();
        index.Build(dir);

        var hits = index.FindByName("*.txt");
        Assert.Equal(2, hits.Count);
        Assert.All(hits, h => Assert.EndsWith(".txt", h));
    }

    [Fact]
    public void FindByName_Regex_FindsMatchingFiles()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "file1.txt"), "x");
        MakeFile(Path.Combine(dir, "file2.txt"), "x");
        MakeFile(Path.Combine(dir, "other.log"), "x");

        var index = MakeIndex();
        index.Build(dir);

        var hits = index.FindByName(@"^file\d+\.\w+$", useRegex: true);
        Assert.Equal(2, hits.Count);
    }

    [Fact]
    public void FindByName_CaseSensitive_Respected()
    {
        var dir = MakeDir("root");
        // На Windows регистр имён не различается ФС — используем разные расширения
        MakeFile(Path.Combine(dir, "a.TXT"), "x");
        MakeFile(Path.Combine(dir, "b.txt"), "x");

        var index = MakeIndex();
        index.Build(dir);

        var insensitive = index.FindByName("*.txt");
        Assert.Equal(2, insensitive.Count);

        var sensitive = index.FindByName("*.txt", caseSensitive: true);
        Assert.Single(sensitive);
        Assert.EndsWith("b.txt", sensitive.Single());
    }

    [Fact]
    public void Build_RespectsMaxDepth()
    {
        var dir = MakeDir("root");
        var level1 = MakeDir(Path.Combine(dir, "l1"));
        var level2 = MakeDir(Path.Combine(level1, "l2"));
        MakeFile(Path.Combine(level2, "deep.txt"), "x");

        var index = MakeIndex();
        index.Build(dir, maxDepth: 2); // обход root (0) и l1 (1); l2 не обходится

        // deep.txt лежит в l2 — не индексируется (l2 не обходился)
        var hits = index.FindByName("deep.txt");
        Assert.Empty(hits);

        // l1 и его содержимое видны (l2 — как имя в каталоге l1)
        var all = index.FindByName("*");
        Assert.Contains(all, h => h.EndsWith("l1"));
        Assert.Contains(all, h => h.EndsWith("l2"));
    }

    [Fact]
    public void Build_UnlimitedDepth_FindsDeepFiles()
    {
        var dir = MakeDir("root");
        var deep = dir;
        for (int i = 0; i < 5; i++)
            deep = MakeDir(Path.Combine(deep, $"l{i}"));
        MakeFile(Path.Combine(deep, "deep.txt"), "x");

        var index = MakeIndex();
        index.Build(dir, maxDepth: 0); // без ограничения

        var hits = index.FindByName("deep.txt");
        Assert.Single(hits);
    }

    [Fact]
    public void Build_IncludesDirectories()
    {
        var dir = MakeDir("root");
        MakeDir(Path.Combine(dir, "sub"));

        var index = MakeIndex();
        index.Build(dir);

        Assert.Equal(1, index.Count);
        var hits = index.FindByName("sub");
        Assert.Single(hits);
        Assert.True(hits.Single().EndsWith("sub"));
    }

    [Fact]
    public void Build_EmptyDirectory_CountZero()
    {
        var dir = MakeDir("empty");
        var index = MakeIndex();
        index.Build(dir);

        Assert.Equal(0, index.Count);
        Assert.True(index.IsIndexed(dir));
    }

    [Fact]
    public void Reset_ClearsIndex()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "x");

        var index = MakeIndex();
        index.Build(dir);
        Assert.Equal(1, index.Count);

        index.Reset();
        Assert.Equal(0, index.Count);
        Assert.False(index.IsIndexed(dir));
    }

    [Fact]
    public void FindByName_AfterReset_Throws()
    {
        var dir = MakeDir("root");
        var index = MakeIndex();
        index.Build(dir);
        index.Reset();

        Assert.Throws<InvalidOperationException>(() => index.FindByName("*"));
    }

    [Fact]
    public void Build_RebuildsFromScratch()
    {
        var dir = MakeDir("root");
        MakeFile(Path.Combine(dir, "a.txt"), "x");

        var index = MakeIndex();
        index.Build(dir);
        Assert.Equal(1, index.Count);

        // Добавляем файл после индексирования — индекс не знает о нём
        MakeFile(Path.Combine(dir, "b.txt"), "x");

        var hits = index.FindByName("*.txt");
        Assert.Single(hits); // только a.txt

        index.Build(dir); // перестроение
        Assert.Equal(2, index.FindByName("*.txt").Count);
    }
}