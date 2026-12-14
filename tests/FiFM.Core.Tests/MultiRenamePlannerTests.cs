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

    // ─── META-05: расширенные возможности ────────────────────────────────

    [Fact]
    public void Build_NumberWidth_PadsNumber()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt"), Entry("b.txt", "/d/b.txt") };
        var options = new MultiRenameOptions { StartNumber = 7, NumberWidth = 3 };

        var result = MultiRenamePlanner.Build(files, "{n}", options);

        Assert.Equal("007", result.Plan[0].NewName);
        Assert.Equal("008", result.Plan[1].NewName);
    }

    [Fact]
    public void Build_NumberStep_AppliesStep()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt"), Entry("b.txt", "/d/b.txt") };
        var options = new MultiRenameOptions { StartNumber = 1, NumberStep = 2 };

        var result = MultiRenamePlanner.Build(files, "{n}", options);

        Assert.Equal("1", result.Plan[0].NewName);
        Assert.Equal("3", result.Plan[1].NewName);
    }

    [Fact]
    public void Build_ReverseNumbering_CountsBackwards()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt"), Entry("b.txt", "/d/b.txt") };
        var options = new MultiRenameOptions { StartNumber = 10, Numbering = NumberingMode.Reverse };

        var result = MultiRenamePlanner.Build(files, "{n}", options);

        // Reverse: первый файл получает наибольший номер (10), второй — 9
        Assert.Equal("10", result.Plan[0].NewName);
        Assert.Equal("9", result.Plan[1].NewName);
    }

    [Fact]
    public void Build_SearchReplace_LiteralAndCaseInsensitive()
    {
        var files = new[] { Entry("ОтЧет.TXT", "/d/a") };
        var options = new MultiRenameOptions
        {
            SearchReplace = [new SearchReplaceRule("ОТЧЕТ", "REPORT")],
        };

        var result = MultiRenamePlanner.Build(files, "{name}", options);

        // По умолчанию регистр не учитывается
        Assert.Equal("REPORT", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_SearchReplace_CaseSensitive_DoesNotMatch()
    {
        var files = new[] { Entry("отчет.txt", "/d/a") };
        var options = new MultiRenameOptions
        {
            SearchReplace = [new SearchReplaceRule("ОТЧЕТ", "REPORT", CaseSensitive: true)],
        };

        var result = MultiRenamePlanner.Build(files, "{name}", options);

        // Регистр не совпал — имя осталось прежним (без изменения)
        Assert.Equal("отчет", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_SearchReplace_Regex_Applies()
    {
        var files = new[] { Entry("img_001.png", "/d/a") };
        var options = new MultiRenameOptions
        {
            SearchReplace = [new SearchReplaceRule("img_(\\d+)", "photo_$1", UseRegex: true)],
        };

        var result = MultiRenamePlanner.Build(files, "{name}", options);

        Assert.Equal("photo_001", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_SearchReplace_InvalidRegex_LeavesNameUnchanged()
    {
        var files = new[] { Entry("a.txt", "/d/a") };
        var options = new MultiRenameOptions
        {
            SearchReplace = [new SearchReplaceRule("[unclosed", "x", UseRegex: true)],
        }
        ;

        var result = MultiRenamePlanner.Build(files, "{name}", options);

        // Некорректный regex не роняет построение — имя без изменений
        Assert.Equal("a", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_DateTokens_UseModifiedTime()
    {
        var modified = new DateTime(2024, 5, 17, 12, 0, 0, DateTimeKind.Utc);
        var files = new[]
        {
            new FileEntry { FullPath = "/d/a.txt", Name = "a.txt", Modified = modified },
        };

        var result = MultiRenamePlanner.Build(files, "{y4}-{m}-{d}_{name}");

        Assert.Equal("2024-05-17_a", result.Plan[0].NewName);
    }

    [Fact]
    public void Build_InvalidOptions_ReportsErrors()
    {
        var files = new[] { Entry("a.txt", "/d/a.txt") };
        var options = new MultiRenameOptions { StartNumber = -1, NumberStep = 0 };

        var result = MultiRenamePlanner.Build(files, "{n}", options);

        Assert.Empty(result.Plan);
        Assert.Contains(result.Errors, e => e.Contains("начальный номер", StringComparison.OrdinalIgnoreCase)
            || e.Contains("шаг", StringComparison.OrdinalIgnoreCase));
    }
}
