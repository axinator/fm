namespace FiFM.Core;

/// <summary>
/// Снимок состояния двух панелей для одной вкладки: пути и параметры
/// отображения (скрытые файлы, маска фильтра). Сериализуем в JSON —
/// вкладки хранятся в конфигурации приложения.
/// </summary>
public sealed class PanelTab
{
    /// <summary>Путь левой панели.</summary>
    public string LeftPath { get; set; } = string.Empty;

    /// <summary>Путь правой панели.</summary>
    public string RightPath { get; set; } = string.Empty;

    /// <summary>Показывать скрытые файлы на левой панели.</summary>
    public bool LeftShowHidden { get; set; }

    /// <summary>Показывать скрытые файлы на правой панели.</summary>
    public bool RightShowHidden { get; set; }

    /// <summary>Маска фильтра левой панели (null — без фильтра).</summary>
    public string? LeftFilterMask { get; set; }

    /// <summary>Маска фильтра правой панели (null — без фильтра).</summary>
    public string? RightFilterMask { get; set; }

    /// <summary>Глубокая копия вкладки.</summary>
    public PanelTab Clone() => new()
    {
        LeftPath = LeftPath,
        RightPath = RightPath,
        LeftShowHidden = LeftShowHidden,
        RightShowHidden = RightShowHidden,
        LeftFilterMask = LeftFilterMask,
        RightFilterMask = RightFilterMask,
    };
}

/// <summary>
/// Набор вкладок для пары панелей. Каждая вкладка хранит собственный путь
/// левой/правой панели и их параметры отображения. Поддерживает добавление,
/// закрытие, переключение вкладок и сохранение в конфигурацию.
/// </summary>
public sealed class TabSetModel
{
    private PanelModel _left;
    private PanelModel _right;

    /// <summary>Вкладки набора (порядок соответствует порядку на панели вкладок).</summary>
    public List<PanelTab> Tabs { get; } = [];

    /// <summary>Индекс активной вкладки.</summary>
    public int ActiveIndex { get; private set; }

    /// <summary>Событие: набор вкладок изменился (добавлена/закрыта/переключена).</summary>
    public event Action? Changed;

    /// <summary>Создаёт набор с одной вкладкой из текущего состояния панелей.</summary>
    public TabSetModel(PanelModel left, PanelModel right)
    {
        _left = left;
        _right = right;
        Tabs.Add(CaptureTab());
    }

    /// <summary>Активная вкладка.</summary>
    public PanelTab Active => Tabs[ActiveIndex];

    /// <summary>
    /// Заменяет панель (левую или правую) новой моделью PanelModel —
    /// используется при подключении к удалённой ФС (FTP/SFTP).
    /// Текущая вкладка запоминает новое состояние панели, а её параметры
    /// отображения (скрытые файлы, фильтр) переносятся на новую панель.
    /// </summary>
    public void SwapPanel(PanelModel newPanel, bool isLeft)
    {
        if (isLeft) _left = newPanel; else _right = newPanel;
        CaptureActive();
    }

    /// <summary>Количество вкладок.</summary>
    public int Count => Tabs.Count;

    /// <summary>Снимает текущее состояние панелей в виде вкладки.</summary>
    public PanelTab CaptureTab() => new()
    {
        LeftPath = _left.CurrentPath,
        RightPath = _right.CurrentPath,
        LeftShowHidden = _left.ShowHidden,
        RightShowHidden = _right.ShowHidden,
        LeftFilterMask = _left.FilterMask,
        RightFilterMask = _right.FilterMask,
    };

    /// <summary>Сохраняет текущее состояние панелей в активную вкладку.</summary>
    public void CaptureActive()
    {
        var captured = CaptureTab();
        var tab = Tabs[ActiveIndex];
        tab.LeftPath = captured.LeftPath;
        tab.RightPath = captured.RightPath;
        tab.LeftShowHidden = captured.LeftShowHidden;
        tab.RightShowHidden = captured.RightShowHidden;
        tab.LeftFilterMask = captured.LeftFilterMask;
        tab.RightFilterMask = captured.RightFilterMask;
    }

    /// <summary>
    /// Применяет состояние вкладки к панелям: восстанавливает скрытые файлы,
    /// фильтры и каталоги. Несуществующие каталоги пропускаются (панель
    /// остаётся на своём месте).
    /// </summary>
    public void Apply(PanelTab tab)
    {
        _left.ShowHidden = tab.LeftShowHidden;
        _right.ShowHidden = tab.RightShowHidden;
        _left.FilterMask = tab.LeftFilterMask;
        _right.FilterMask = tab.RightFilterMask;
        if (!TryNavigate(_left, tab.LeftPath)) _left.Refresh();
        if (!TryNavigate(_right, tab.RightPath)) _right.Refresh();
    }

    /// <summary>
    /// Добавляет новую вкладку с указанными путями и делает её активной.
    /// Текущее состояние панелей предварительно сохраняется в прежнюю вкладку.
    /// Возвращает индекс новой вкладки.
    /// </summary>
    public int AddTab(string leftPath, string rightPath)
    {
        CaptureActive();
        var tab = new PanelTab
        {
            LeftPath = leftPath,
            RightPath = rightPath,
            LeftShowHidden = _left.ShowHidden,
            RightShowHidden = _right.ShowHidden,
            LeftFilterMask = _left.FilterMask,
            RightFilterMask = _right.FilterMask,
        };
        Tabs.Add(tab);
        ActiveIndex = Tabs.Count - 1;
        Apply(tab);
        Changed?.Invoke();
        return ActiveIndex;
    }

    /// <summary>
    /// Закрывает вкладку с указанным индексом. Последнюю вкладку закрыть нельзя.
    /// После закрытия панели показывают состояние новой активной вкладки.
    /// </summary>
    public void CloseTab(int index)
    {
        if (index < 0 || index >= Tabs.Count || Tabs.Count <= 1) return;
        Tabs.RemoveAt(index);
        if (ActiveIndex >= Tabs.Count) ActiveIndex = Tabs.Count - 1;
        else if (ActiveIndex > index) ActiveIndex--;
        Apply(Active);
        Changed?.Invoke();
    }

    /// <summary>
    /// Переключается на вкладку с указанным индексом: текущее состояние панелей
    /// сохраняется в прежнюю вкладку, затем применяется состояние новой.
    /// </summary>
    public void SelectTab(int index)
    {
        if (index < 0 || index >= Tabs.Count || index == ActiveIndex) return;
        CaptureActive();
        ActiveIndex = index;
        Apply(Active);
        Changed?.Invoke();
    }

    /// <summary>Переключается на следующую вкладку (по кругу).</summary>
    public void NextTab() => SelectTab((ActiveIndex + 1) % Tabs.Count);

    /// <summary>Переключается на предыдущую вкладку (по кругу).</summary>
    public void PreviousTab() => SelectTab((ActiveIndex - 1 + Tabs.Count) % Tabs.Count);

    /// <summary>
    /// Заменяет набор вкладок сохранёнными (загрузка из конфигурации) и
    /// применяет активную. Пустой список игнорируется.
    /// </summary>
    public void RestoreTabs(List<PanelTab> tabs, int activeIndex)
    {
        if (tabs.Count == 0) return;
        Tabs.Clear();
        Tabs.AddRange(tabs.Select(t => t.Clone()));
        ActiveIndex = Math.Clamp(activeIndex, 0, Tabs.Count - 1);
        Apply(Active);
        Changed?.Invoke();
    }

    /// <summary>
    /// Переходит по пути, если каталог существует и отличается от текущего.
    /// Возвращает true только при реальном переходе; false — если путь пуст,
    /// совпадает с текущим или каталог не найден (в этих случаях панель нужно
    /// перестроить отдельно, чтобы применить новые параметры отображения).
    /// </summary>
    private static bool TryNavigate(PanelModel panel, string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (string.Equals(panel.CurrentPath, path, StringComparison.Ordinal)) return false;
        try
        {
            panel.NavigateTo(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
    }
}