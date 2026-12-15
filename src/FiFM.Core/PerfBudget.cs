namespace FiFM.Core;

/// <summary>
/// PERF-02 «Бюджеты производительности»: эталонные значения из таблицы
/// бюджетов docs/PLAN-18-27.md. Используются бенчмарк-тестами (категория Perf)
/// как верхняя граница; при превышении бюджет считается нарушенным.
/// </summary>
public static class PerfBudget
{
    /// <summary>Холодный старт до готовой панели, мс (SSD, без сети).</summary>
    public const int ColdStartMs = 700;

    /// <summary>Каталог 100 000 файлов: первый экран, мс.</summary>
    public const int FirstScreenMs = 400;

    /// <summary>Каталог 100 000 файлов: полный список, мс.</summary>
    public const int FullListMs = 2000;

    /// <summary>Кадр скролла 100 000 строк, мс (60 FPS).</summary>
    public const int ScrollFrameMs = 16;

    /// <summary>Память на 100 000 строк сверх базовой, МБ.</summary>
    public const int MemoryPer100kRowsMb = 150;

    /// <summary>Отмена обхода 1 млн файлов: задержка реакции, мс.</summary>
    public const int CancelLatencyMs = 100;

    /// <summary>Загрузка UI-потока при копировании, доля (0..1).</summary>
    public const double CopyUiThreadShare = 0.10;

    /// <summary>Файл 10 ГБ в просмотрщике: первый экран, мс.</summary>
    public const int ViewerFirstScreenMs = 500;

    /// <summary>Файл 10 ГБ в просмотрщике: память, МБ.</summary>
    public const int ViewerMemoryMb = 200;

    /// <summary>Поиск по индексу 1 млн имён, мс.</summary>
    public const int IndexSearchMs = 100;

    /// <summary>Допустимая деградация производительности относительно базовой линии, доля.</summary>
    public const double MaxDegradation = 0.15;
}
