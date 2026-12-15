using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты навигации просмотрщика (VIEW-08).</summary>
public class ViewerNavigatorTests
{
    private static readonly string[] Paths = ["/a.txt", "/b.txt", "/c.txt"];

    [Fact]
    public void Next_MovesForward()
    {
        Assert.Equal(1, ViewerNavigator.Next(Paths, "/a.txt"));
    }

    [Fact]
    public void Next_Last_WrapsToFirst()
    {
        Assert.Equal(0, ViewerNavigator.Next(Paths, "/c.txt"));
    }

    [Fact]
    public void Previous_MovesBackward()
    {
        Assert.Equal(0, ViewerNavigator.Previous(Paths, "/b.txt"));
        Assert.Equal(1, ViewerNavigator.Previous(Paths, "/c.txt"));
    }

    [Fact]
    public void Previous_First_WrapsToLast()
    {
        Assert.Equal(2, ViewerNavigator.Previous(Paths, "/a.txt"));
    }

    [Fact]
    public void Next_NotFound_ReturnsMinusOne()
    {
        Assert.Equal(-1, ViewerNavigator.Next(Paths, "/zzz.txt"));
    }

    [Fact]
    public void Previous_NotFound_ReturnsMinusOne()
    {
        Assert.Equal(-1, ViewerNavigator.Previous(Paths, "/zzz.txt"));
    }

    [Fact]
    public void EmptyList_ReturnsMinusOne()
    {
        Assert.Equal(-1, ViewerNavigator.Next([], "/a.txt"));
        Assert.Equal(-1, ViewerNavigator.Previous([], "/a.txt"));
    }

    [Fact]
    public void SingleElement_NextAndPrevious_StayOnIt()
    {
        var single = new[] { "/only.txt" };
        Assert.Equal(0, ViewerNavigator.Next(single, "/only.txt"));
        Assert.Equal(0, ViewerNavigator.Previous(single, "/only.txt"));
    }

    [Fact]
    public void NullList_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => ViewerNavigator.Next(null!, "/a.txt"));
    }

    [Fact]
    public void CaseSensitive_Ordinal()
    {
        var paths = new[] { "/A.txt", "/a.txt" };
        Assert.Equal(1, ViewerNavigator.Next(paths, "/A.txt"));
    }
}
