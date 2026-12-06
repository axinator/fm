using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты массового переименования (Ctrl+M).</summary>
public class MultiRenamePlannerTests : TempDirFixture
{
    private static FileEntry Entry(string name, string path) => new()
    {
        FullPath = path,
        Name = name,
        IsDirectory = false,
    };

    [Fact]
    public void Build_NumberToken_Sequence()
    {
        var files = new[]
        {
            Entry("a.txt", "/d/a.txt"),
            Entry("b.txt", "/d/b.txt"),
        };

        var result = MultiRenamePlanner.Build(files, "photo_{n}");

        Assert.Empty(result.Errors);
        Assert.Equal("photo_1", result.Plan[0].NewName);
        Assert.Equal("photo_2", result.Plan[1].NewName);
    }

    [Fact]
    public void Build_StartNumber_Respected()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt") };

        var result = MultiRenamePlanner.Build(files, "{n}", 10);

        Assert.Equal("10", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_NameAndExtTokens()
    {
        var files = new[] { Entry("report.final.txt", "/d/report.final.txt") };

        var result = MultiRenamePlanner.Build(files, "{name}_{ext}");

        // {name} — имя без расширения (с точками внутри), {ext} — расширение без точки
        Assert.Equal("report.final_txt", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_EmptyTemplate_ReportsError()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt") };

        var result = MultiRenamePlanner.Build(files, "");

        Assert.Empty(result.Plan);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Build_InvalidCharacters_ReportsError()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt") };

        var result = MultiRenamePlanner.Build(files, "bad*name");

        Assert.Empty(result.Plan);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Build_DuplicateNames_ReportsError()
    {
        var files = new[]
        {
            Entry("a.txt", "/d/a.txt"),
            Entry("b.txt", "/d/b.txt"),
        };

        var result = MultiRenamePlanner.Build(files, "same");

        // Первый файл получает имя, второй помечается как дубликат и пропускается
        Assert.Single(result.Plan);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Apply_RenamesFiles()
    {
        var p1 = MakeFile("a.txt");
        var p2 = MakeFile("b.txt");
        var files = new[] { Entry("a.txt", p1), Entry("b.txt", p2) };

        var plan = MultiRenamePlanner.Build(files, "img_{n}").Plan;
        var result = MultiRenamePlanner.Apply(new FileOperations(Fs), plan);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.ProcessedCount);
        // Шаблон "img_{n}" не сохраняет расширение — имена получают вид img_1, img_2
        Assert.True(File.Exists(Path.Combine(Root, "img_1")));
        Assert.True(File.Exists(Path.Combine(Root, "img_2")));
        Assert.False(File.Exists(p1));
    }

    [Fact]
    public void Apply_MissingSource_ReportsError()
    {
        var p1 = MakeFile("a.txt");
        var files = new[] { Entry("a.txt", p1) };

        File.Delete(p1);
        var plan = MultiRenamePlanner.Build(files, "new_{n}").Plan;
        var result = MultiRenamePlanner.Apply(new FileOperations(Fs), plan);

        Assert.False(result.Succeeded);
        Assert.NotEmpty(result.Errors);
    }
}
