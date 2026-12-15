namespace FiFM.Core;

/// <summary>Состояние просмотра изображения: масштаб и поворот (VIEW-04).</summary>
/// <param name="Zoom">Масштаб (1.0 — 100%).</param>
/// <param name="RotationDegrees">Поворот в градусах, кратный 90 (0/90/180/270).</param>
/// <param name="Fit">Признак «вписать в окно» (масштаб вычисляется под окно).</param>
public sealed record ImageViewState(double Zoom, int RotationDegrees, bool Fit)
{
    /// <summary>Начальное состояние: 100%, без поворота.</summary>
    public static ImageViewState Initial { get; } = new(1.0, 0, false);

    /// <summary>Проверяет корректность состояния.</summary>
    public void Validate()
    {
        if (Zoom <= 0)
            throw new ArgumentOutOfRangeException(nameof(Zoom), "Масштаб должен быть положительным.");
        if (RotationDegrees % 90 != 0)
            throw new ArgumentException("Поворот должен быть кратен 90 градусам.", nameof(RotationDegrees));
    }
}

/// <summary>
/// Операции просмотра изображения (VIEW-04): масштабирование с ограничением,
/// поворот на 90 градусов и вычисление масштаба «вписать в окно».
/// </summary>
public static class ImageViewer
{
    /// <summary>Минимальный масштаб.</summary>
    public const double MinZoom = 0.05;

    /// <summary>Максимальный масштаб.</summary>
    public const double MaxZoom = 20.0;

    /// <summary>Шаг масштабирования (умножение/деление).</summary>
    public const double ZoomStep = 1.25;

    /// <summary>Увеличивает масштаб в <see cref="ZoomStep"/> раз (с ограничением).</summary>
    public static double ZoomIn(double zoom) =>
        Clamp(zoom * ZoomStep);

    /// <summary>Уменьшает масштаб в <see cref="ZoomStep"/> раз (с ограничением).</summary>
    public static double ZoomOut(double zoom) =>
        Clamp(zoom / ZoomStep);

    /// <summary>Сбрасывает масштаб к 100%.</summary>
    public static double ResetZoom() => 1.0;

    /// <summary>Поворачивает на +90 градусов (по часовой).</summary>
    public static int RotateClockwise(int degrees) => (degrees + 90) % 360;

    /// <summary>Поворачивает на −90 градусов (против часовой).</summary>
    public static int RotateCounterClockwise(int degrees) => (degrees + 270) % 360;

    /// <summary>
    /// Вычисляет масштаб «вписать в окно»: минимальная из долей сторон,
    /// с ограничением [<see cref="MinZoom"/>, <see cref="MaxZoom"/>].
    /// </summary>
    public static double ComputeFitZoom(double imageWidth, double imageHeight, double windowWidth, double windowHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0)
            throw new ArgumentException("Размеры изображения должны быть положительными.");
        if (windowWidth <= 0 || windowHeight <= 0)
            throw new ArgumentException("Размеры окна должны быть положительными.");

        var fit = Math.Min(windowWidth / imageWidth, windowHeight / imageHeight);
        return Clamp(fit);
    }

    /// <summary>Ограничивает масштаб диапазоном [MinZoom, MaxZoom].</summary>
    public static double Clamp(double zoom) =>
        Math.Clamp(zoom, MinZoom, MaxZoom);
}