namespace FiFM.Core;

/// <summary>
/// Режимы отображения панели (PNL-04): «подробно» (таблица со столбцами),
/// «компактно» (только имена, мелкий шрифт), «плитки» (крупные иконки,
/// ограничение числа элементов в строке). Сервис хранит режимы для левой
/// и правой панели и выдаёт параметры отрисовки.
/// </summary>
public static class PanelViewModes
{
    /// <summary>Режим отображения элементов панели.</summary>
    public enum ViewMode
    {
        /// <summary>Подробный список со столбцами.</summary>
        Details,
        /// <summary>Компактный список (мелкий шрифт, без столбцов).</summary>
        Compact,
        /// <summary>Плитки (крупные подписи, ограниченная длина строки).</summary>
        Tiles,
    }

    /// <summary>Максимум элементов в строке в режиме плиток.</summary>
    public const int TilesPerRow = 6;

    /// <summary>Максимальная длина подписи плитки в символах.</summary>
    public const int TilesMaxNameLength = 18;

    /// <summary>Размер шрифта списка по режиму (pt).</summary>
    public static double FontSize(ViewMode mode) => mode switch
    {
        ViewMode.Compact => 10.0,
        ViewMode.Tiles => 14.0,
        _ => 12.0,
    };

    /// <summary>Показывать ли столбцы заголовка в режиме.</summary>
    public static bool ShowColumns(ViewMode mode) => mode == ViewMode.Details;

    /// <summary>Ограничение длины имени по режиму; 0 — без ограничения.</summary>
    public static int MaxNameLength(ViewMode mode) =>
        mode == ViewMode.Tiles ? TilesMaxNameLength : 0;

    /// <summary>Обрезать имя до <see cref="TilesMaxNameLength"/> с многоточием (для плиток).</summary>
    public static string FormatTileName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name.Length <= TilesMaxNameLength) return name;
        return string.Concat(name.AsSpan(0, TilesMaxNameLength - 1).ToString(), '…');
    }

    /// <summary>Число элементов в строке (для раскладки плиток); 0 — списочный режим.</summary>
    public static int PerRow(ViewMode mode) => mode == ViewMode.Tiles ? TilesPerRow : 0;
}