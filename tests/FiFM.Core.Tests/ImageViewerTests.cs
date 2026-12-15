using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты просмотра изображений (VIEW-04).</summary>
public class ImageViewerTests
{
    [Fact]
    public void InitialState_Is100Percent()
    {
        Assert.Equal(1.0, ImageViewState.Initial.Zoom);
        Assert.Equal(0, ImageViewState.Initial.RotationDegrees);
        Assert.False(ImageViewState.Initial.Fit);
    }

    [Fact]
    public void ZoomIn_MultipliesByStep()
    {
        Assert.Equal(ImageViewer.ZoomStep, ImageViewer.ZoomIn(1.0), precision: 6);
    }

    [Fact]
    public void ZoomOut_DividesByStep()
    {
        Assert.Equal(1.0 / ImageViewer.ZoomStep, ImageViewer.ZoomOut(1.0), precision: 6);
    }

    [Fact]
    public void ZoomIn_ClampedAtMax()
    {
        Assert.Equal(ImageViewer.MaxZoom, ImageViewer.ZoomIn(ImageViewer.MaxZoom));
    }

    [Fact]
    public void ZoomOut_ClampedAtMin()
    {
        Assert.Equal(ImageViewer.MinZoom, ImageViewer.ZoomOut(ImageViewer.MinZoom));
    }

    [Fact]
    public void RotateClockwise_FullCycle()
    {
        Assert.Equal(90, ImageViewer.RotateClockwise(0));
        Assert.Equal(180, ImageViewer.RotateClockwise(90));
        Assert.Equal(270, ImageViewer.RotateClockwise(180));
        Assert.Equal(0, ImageViewer.RotateClockwise(270));
    }

    [Fact]
    public void RotateCounterClockwise_FullCycle()
    {
        Assert.Equal(270, ImageViewer.RotateCounterClockwise(0));
        Assert.Equal(0, ImageViewer.RotateCounterClockwise(90));
    }

    [Fact]
    public void ComputeFitZoom_FitsWidth()
    {
        // изображение 2000x1000 в окно 1000x1000: ширина ограничивает (0.5)
        Assert.Equal(0.5, ImageViewer.ComputeFitZoom(2000, 1000, 1000, 1000), precision: 6);
    }

    [Fact]
    public void ComputeFitZoom_FitsHeight()
    {
        // изображение 1000x2000 в окно 1000x1000: высота ограничивает (0.5)
        Assert.Equal(0.5, ImageViewer.ComputeFitZoom(1000, 2000, 1000, 1000), precision: 6);
    }

    [Fact]
    public void ComputeFitZoom_Clamped()
    {
        // маленькое изображение в большом окне — масштаб упирается в максимум
        Assert.Equal(ImageViewer.MaxZoom, ImageViewer.ComputeFitZoom(10, 10, 10_000, 10_000));
    }

    [Fact]
    public void ComputeFitZoom_BadSizes_Throws()
    {
        Assert.Throws<ArgumentException>(() => ImageViewer.ComputeFitZoom(0, 10, 100, 100));
        Assert.Throws<ArgumentException>(() => ImageViewer.ComputeFitZoom(10, 10, -1, 100));
    }

    [Fact]
    public void Clamp_Range()
    {
        Assert.Equal(ImageViewer.MinZoom, ImageViewer.Clamp(0.001));
        Assert.Equal(ImageViewer.MaxZoom, ImageViewer.Clamp(1000));
        Assert.Equal(2.0, ImageViewer.Clamp(2.0));
    }

    [Fact]
    public void State_Validate_BadRotation_Throws()
    {
        var state = new ImageViewState(1.0, 45, false);
        Assert.Throws<ArgumentException>(() => state.Validate());
    }

    [Fact]
    public void State_Validate_BadZoom_Throws()
    {
        var state = new ImageViewState(0, 0, false);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.Validate());
    }

    [Fact]
    public void State_Validate_Good_DoesNotThrow()
    {
        new ImageViewState(1.0, 270, true).Validate();
    }
}
