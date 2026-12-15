using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты режимов отображения панели (PNL-04).</summary>
public sealed class PanelViewModesTests
{
    [Theory]
    [InlineData(PanelViewModes.ViewMode.Details, 12.0)]
    [InlineData(PanelViewModes.ViewMode.Compact, 10.0)]
    [InlineData(PanelViewModes.ViewMode.Tiles, 14.0)]
    public void FontSize_ByMode(PanelViewModes.ViewMode mode, double expected) =>
        Assert.Equal(expected, PanelViewModes.FontSize(mode));

    [Fact]
    public void ShowColumns_OnlyDetails()
    {
        Assert.True(PanelViewModes.ShowColumns(PanelViewModes.ViewMode.Details));
        Assert.False(PanelViewModes.ShowColumns(PanelViewModes.ViewMode.Compact));
        Assert.False(PanelViewModes.ShowColumns(PanelViewModes.ViewMode.Tiles));
    }

    [Fact]
    public void PerRow_TilesOnly()
    {
        Assert.Equal(0, PanelViewModes.PerRow(PanelViewModes.ViewMode.Details));
        Assert.Equal(0, PanelViewModes.PerRow(PanelViewModes.ViewMode.Compact));
        Assert.Equal(PanelViewModes.TilesPerRow, PanelViewModes.PerRow(PanelViewModes.ViewMode.Tiles));
    }

    [Fact]
    public void MaxNameLength_TilesOnly()
    {
        Assert.Equal(0, PanelViewModes.MaxNameLength(PanelViewModes.ViewMode.Details));
        Assert.Equal(0, PanelViewModes.MaxNameLength(PanelViewModes.ViewMode.Compact));
        Assert.Equal(PanelViewModes.TilesMaxNameLength, PanelViewModes.MaxNameLength(PanelViewModes.ViewMode.Tiles));
    }

    [Fact]
    public void FormatTileName_ShortName_Unchanged() =>
        Assert.Equal("отчёт.txt", PanelViewModes.FormatTileName("отчёт.txt"));

    [Fact]
    public void FormatTileName_LongName_TruncatedWithEllipsis()
    {
        var longName = new string('ф', 40);
        var result = PanelViewModes.FormatTileName(longName);
        Assert.Equal(PanelViewModes.TilesMaxNameLength, result.Length);
        Assert.EndsWith("…", result);
    }

    [Fact]
    public void FormatTileName_NullOrEmpty_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => PanelViewModes.FormatTileName(null!));
        Assert.Throws<ArgumentException>(() => PanelViewModes.FormatTileName("   "));
    }

    [Fact]
    public void Config_DefaultViewMode_IsDetails()
    {
        var config = new AppConfig();
        Assert.Equal(PanelViewModes.ViewMode.Details, config.Left.ViewMode);
        Assert.Equal(PanelViewModes.ViewMode.Details, config.Right.ViewMode);
    }

    [Fact]
    public void Config_Clone_PreservesViewMode()
    {
        var config = new AppConfig();
        config.Left.ViewMode = PanelViewModes.ViewMode.Tiles;
        config.Right.ViewMode = PanelViewModes.ViewMode.Compact;
        var clone = config.Clone();
        Assert.Equal(PanelViewModes.ViewMode.Tiles, clone.Left.ViewMode);
        Assert.Equal(PanelViewModes.ViewMode.Compact, clone.Right.ViewMode);
    }
}