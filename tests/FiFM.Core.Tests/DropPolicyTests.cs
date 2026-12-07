using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>Тесты политики drag&drop (Этап 15): валидация целей и модификаторы.</summary>
public class DropPolicyTests
{
    [Fact]
    public void CanDrop_DifferentDirectory_Allowed()
    {
        var target = Path.Combine(Path.GetTempPath(), "dst");
        var source = Path.Combine(Path.GetTempPath(), "src", "file.txt");
        Assert.True(DropPolicy.CanDrop(target, [source]));
    }

    [Fact]
    public void CanDrop_SameDirectory_Denied()
    {
        var dir = Path.Combine(Path.GetTempPath(), "same");
        var source = Path.Combine(dir, "file.txt");
        Assert.False(DropPolicy.CanDrop(dir, [source]));
    }

    [Fact]
    public void CanDrop_SubdirectoryOfSource_Denied()
    {
        var source = Path.Combine(Path.GetTempPath(), "src", "file.txt");
        var subdir = Path.Combine(Path.GetTempPath(), "src", "sub");
        Assert.False(DropPolicy.CanDrop(subdir, [source]));
    }

    [Fact]
    public void CanDrop_EmptyTarget_Denied()
    {
        Assert.False(DropPolicy.CanDrop("", [@"C:\a.txt"]));
        Assert.False(DropPolicy.CanDrop("   ", [@"C:\a.txt"]));
    }

    [Fact]
    public void CanDrop_MultipleSources_OneInvalid_Denied()
    {
        var target = Path.Combine(Path.GetTempPath(), "dst");
        Assert.False(DropPolicy.CanDrop(target, [@"C:\a.txt", ""]));
    }

    [Theory]
    [InlineData(false, false, DropAction.Cancel)] // без модификаторов — запрос выбора
    [InlineData(true, false, DropAction.Copy)]    // Ctrl — копирование
    [InlineData(false, true, DropAction.Move)]    // Shift — перемещение
    [InlineData(true, true, DropAction.Cancel)]   // конфликт — отмена
    public void ActionFromModifiers_MapsCorrectly(bool ctrl, bool shift, DropAction expected)
    {
        Assert.Equal(expected, DropPolicy.ActionFromModifiers(ctrl, shift));
    }
}