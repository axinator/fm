namespace FiFM.Core;

/// <summary>
/// Плотность интерфейса (UI-06): масштаб шрифта/отступов.
/// Хранится в конфигурации; применяется к панелям через масштаб шрифта.
/// </summary>
public static class UiDensity
{
    /// <summary>Минимальный масштаб.</summary>
    public const double MinScale = 0.8;

    /// <summary>Максимальный масштаб.</summary>
    public const double MaxScale = 2.0;

    /// <summary>Шаг масштабирования (Ctrl + колесо мыши, UI-07).</summary>
    public const double Step = 0.1;

    /// <summary>
    /// Применяет изменение масштаба (+1/-1 шаг) с ограничением диапазона;
    /// результат округляется до сотых, чтобы избежать накопления погрешности.
    /// </summary>
    public static double Zoom(double currentScale, int direction)
    {
        var target = currentScale + direction * Step;
        target = Math.Clamp(target, MinScale, MaxScale);
        return Math.Round(target, 2);
    }
}
