using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты построчного сравнения файлов (LCS-diff, этап 9).
/// </summary>
public class FileDiffTests : TempDirFixture
{
    [Fact]
    public void Diff_IdenticalTexts_AllSame()
    {
        var result = FileDiff.Diff("a\nb\nc", "a\nb\nc");

        Assert.All(result, line => Assert.Equal(DiffLineKind.Same, line.Kind));
        Assert.Equal(3, result.Count);
        Assert.Equal((1, 1), (result[0].LeftNumber, result[0].RightNumber));
        Assert.Equal((3, 3), (result[2].LeftNumber, result[2].RightNumber));
    }

    [Fact]
    public void Diff_AddedLines_MarkedAsAdded()
    {
        var result = FileDiff.Diff("a\nc", "a\nb\nc");

        Assert.Equal(
            new[]
            {
                new DiffLine(DiffLineKind.Same, "a", 1, 1),
                new DiffLine(DiffLineKind.Added, "b", 0, 2),
                new DiffLine(DiffLineKind.Same, "c", 2, 3),
            },
            result);
    }

    [Fact]
    public void Diff_RemovedLines_MarkedAsRemoved()
    {
        var result = FileDiff.Diff("a\nb\nc", "a\nc");

        Assert.Equal(
            new[]
            {
                new DiffLine(DiffLineKind.Same, "a", 1, 1),
                new DiffLine(DiffLineKind.Removed, "b", 2, 0),
                new DiffLine(DiffLineKind.Same, "c", 3, 2),
            },
            result);
    }

    [Fact]
    public void Diff_ChangedLine_ProducesRemovedAndAdded()
    {
        var result = FileDiff.Diff("a\nX\nc", "a\nY\nc");

        Assert.Contains(result, l => l.Kind == DiffLineKind.Removed && l.Text == "X");
        Assert.Contains(result, l => l.Kind == DiffLineKind.Added && l.Text == "Y");
        Assert.Equal(2, result.Count(l => l.Kind == DiffLineKind.Same));
    }

    [Fact]
    public void Diff_EmptyTexts_EmptyResult()
    {
        Assert.Empty(FileDiff.Diff("", ""));
    }

    [Fact]
    public void Diff_EmptyLeft_AllAdded()
    {
        var result = FileDiff.Diff("", "a\nb");

        Assert.Equal(2, result.Count);
        Assert.All(result, line => Assert.Equal(DiffLineKind.Added, line.Kind));
    }

    [Fact]
    public void Diff_TrailingNewline_Ignored()
    {
        // «a\n» и «a» дают один и тот же набор строк
        Assert.All(FileDiff.Diff("a\n", "a"), line => Assert.Equal(DiffLineKind.Same, line.Kind));
    }

    [Fact]
    public void Diff_CrlfNormalized()
    {
        var result = FileDiff.Diff("a\r\nb", "a\nb");

        Assert.All(result, line => Assert.Equal(DiffLineKind.Same, line.Kind));
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void Diff_LargeInput_IsCappedAndFast()
    {
        // 5000 строк с каждой стороны — выше лимита MaxLines, должно обрезаться и не упасть
        var left = string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"line {i}"));
        var right = string.Join("\n", Enumerable.Range(0, 5000).Select(i => $"line {i}x"));

        var result = FileDiff.Diff(left, right);

        Assert.NotEmpty(result);
        // после обрезки по MaxLines строк результат не может превышать 2*MaxLines
        Assert.InRange(result.Count, 0, 2 * FileDiff.MaxLines);
    }

    [Fact]
    public void DiffFiles_ReadsFromFileSystem()
    {
        var leftFile = MakeFile("left.txt", "a\nb\nc");
        var rightFile = MakeFile("right.txt", "a\nB\nc");

        var result = FileDiff.DiffFiles(Fs, leftFile, rightFile);

        Assert.Contains(result, l => l.Kind == DiffLineKind.Same && l.Text == "a");
        Assert.Contains(result, l => l.Kind == DiffLineKind.Removed && l.Text == "b");
        Assert.Contains(result, l => l.Kind == DiffLineKind.Added && l.Text == "B");
    }

    [Fact]
    public void DiffFiles_LargeFile_IsTruncatedWithMarker()
    {
        var leftFile = MakeFile("big-left.txt", new string('x', 100));
        var rightFile = MakeFile("big-right.txt", new string('x', 100));
        // маленький лимит — файл «обрезается»
        var result = FileDiff.DiffFiles(Fs, leftFile, rightFile, maxBytes: 50);

        Assert.Contains(result, l => l.Text.Contains("обрезан"));
    }
}