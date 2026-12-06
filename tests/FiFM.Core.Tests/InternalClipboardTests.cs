using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты внутреннего буфера обмена (Ctrl+C/X/V).</summary>
public class InternalClipboardTests
{
    [Fact]
    public void Empty_ByDefault()
    {
        var clip = new InternalClipboard();
        Assert.False(clip.HasContent);
        Assert.Equal(ClipboardOperation.None, clip.Operation);
        Assert.Empty(clip.Paths);
    }

    [Fact]
    public void SetCopy_StoresPathsAndOperation()
    {
        var clip = new InternalClipboard();
        clip.SetCopy(["/a/b.txt", "/a/c.txt"]);

        Assert.True(clip.HasContent);
        Assert.Equal(ClipboardOperation.Copy, clip.Operation);
        Assert.Equal(["/a/b.txt", "/a/c.txt"], clip.Paths);
    }

    [Fact]
    public void SetCut_StoresPathsAndOperation()
    {
        var clip = new InternalClipboard();
        clip.SetCut(["/a/dir"]);

        Assert.True(clip.HasContent);
        Assert.Equal(ClipboardOperation.Cut, clip.Operation);
    }

    [Fact]
    public void Clear_ResetsState()
    {
        var clip = new InternalClipboard();
        clip.SetCopy(["/a/b.txt"]);
        clip.Clear();

        Assert.False(clip.HasContent);
        Assert.Equal(ClipboardOperation.None, clip.Operation);
        Assert.Empty(clip.Paths);
    }

    [Fact]
    public void SetCopy_ReplacesPreviousContent()
    {
        var clip = new InternalClipboard();
        clip.SetCopy(["/a/old.txt"]);
        clip.SetCopy(["/a/new.txt"]);

        Assert.Equal(["/a/new.txt"], clip.Paths);
    }
}
