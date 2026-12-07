using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты правил подсветки имён (Этап 15): маска, regex, фильтр типа, приоритет.</summary>
public class HighlightRuleTests
{
    private static FileEntry File(string name, FileAttributes attrs = FileAttributes.Normal) => new()
    {
        FullPath = Path.Combine(Path.GetTempPath(), name),
        Name = name,
        Size = 10,
        Attributes = attrs,
    };

    private static FileEntry Dir(string name) => new()
    {
        FullPath = Path.Combine(Path.GetTempPath(), name),
        Name = name,
        IsDirectory = true,
    };

    [Fact]
    public void Mask_MatchesCaseInsensitive()
    {
        var rule = new HighlightRule { Pattern = "*.TXT" };
        Assert.True(rule.Matches(File("report.txt")));
        Assert.True(rule.Matches(File("REPORT.TXT")));
        Assert.False(rule.Matches(File("report.doc")));
    }

    [Fact]
    public void Mask_QuestionMark_SingleCharacter()
    {
        var rule = new HighlightRule { Pattern = "file?.log" };
        Assert.True(rule.Matches(File("file1.log")));
        Assert.False(rule.Matches(File("file12.log")));
        Assert.False(rule.Matches(File("file.log")));
    }

    [Fact]
    public void Regex_MatchesByName()
    {
        var rule = new HighlightRule { RegexPattern = @"^tmp\d+" };
        Assert.True(rule.Matches(File("tmp123.dat")));
        Assert.False(rule.Matches(File("data.tmp123")));
    }

    [Fact]
    public void InvalidRegex_DoesNotMatch()
    {
        var rule = new HighlightRule { RegexPattern = "[unclosed" };
        Assert.False(rule.Matches(File("anything")));
    }

    [Fact]
    public void Target_Files_Only()
    {
        var rule = new HighlightRule { Pattern = "*", Target = HighlightTarget.Files };
        Assert.True(rule.Matches(File("a.txt")));
        Assert.False(rule.Matches(Dir("docs")));
    }

    [Fact]
    public void Target_Directories_Only()
    {
        var rule = new HighlightRule { Pattern = "*", Target = HighlightTarget.Directories };
        Assert.True(rule.Matches(Dir("docs")));
        Assert.False(rule.Matches(File("a.txt")));
    }

    [Fact]
    public void EmptyRule_NeverMatches()
    {
        var rule = new HighlightRule(); // без условий
        Assert.False(rule.Matches(File("a.txt")));
        Assert.False(rule.Matches(Dir("docs")));
    }

    [Fact]
    public void ParentEntry_NotHighlighted()
    {
        var rule = new HighlightRule { Pattern = "*" };
        Assert.False(rule.Matches(FileEntry.ParentEntry));
    }

    [Fact]
    public void Evaluator_FirstMatchWins()
    {
        var rules = new List<HighlightRule>
        {
            new() { Pattern = "*.log", Color = "#FF0000" },
            new() { Pattern = "*.txt", Color = "#00FF00" },
        };
        Assert.Equal("#FF0000", HighlightEvaluator.GetColor(File("a.log"), rules));
        Assert.Equal("#00FF00", HighlightEvaluator.GetColor(File("a.txt"), rules));
        Assert.Null(HighlightEvaluator.GetColor(File("a.doc"), rules));
    }

    [Fact]
    public void Evaluator_EmptyColor_Ignored()
    {
        var rules = new List<HighlightRule> { new() { Pattern = "*", Color = "" } };
        Assert.Null(HighlightEvaluator.GetColor(File("a.txt"), rules));
    }
}