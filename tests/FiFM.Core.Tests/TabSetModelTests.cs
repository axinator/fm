using System.Text.Json;
using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты набора вкладок панелей: создание, независимость вкладок,
/// переключение, закрытие, захват состояния и сериализация.
/// </summary>
public class TabSetModelTests : TempDirFixture
{
    private (PanelModel Left, PanelModel Right) MakePanels(string leftDir, string rightDir)
        => (new PanelModel(Fs, leftDir), new PanelModel(Fs, rightDir));

    /// <summary>Конструктор создаёт одну вкладку из текущего состояния панелей.</summary>
    [Fact]
    public void Constructor_CreatesOneTab()
    {
        var l = MakeDir("l"); var r = MakeDir("r");
        var (left, right) = MakePanels(l, r);
        var tabs = new TabSetModel(left, right);
        Assert.Equal(1, tabs.Count);
        Assert.Equal(0, tabs.ActiveIndex);
        Assert.Equal(l, tabs.Active.LeftPath);
        Assert.Equal(r, tabs.Active.RightPath);
    }

    /// <summary>Добавление новой вкладки делает её активной и применяет пути.</summary>
    [Fact]
    public void AddTab_CreatesAndActivatesNewTab()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);

        var index = tabs.AddTab(l2, r2);

        Assert.Equal(1, index);
        Assert.Equal(2, tabs.Count);
        Assert.Equal(1, tabs.ActiveIndex);
        Assert.Equal(l2, left.CurrentPath);
        Assert.Equal(r2, right.CurrentPath);
    }

    /// <summary>Добавление вкладки сохраняет состояние прежней вкладки.</summary>
    [Fact]
    public void AddTab_PreservesPreviousTabState()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);

        tabs.AddTab(l2, r2);
        // Прежняя вкладка помнит свои пути, несмотря на переключение
        Assert.Equal(l1, tabs.Tabs[0].LeftPath);
        Assert.Equal(r1, tabs.Tabs[0].RightPath);
    }

    /// <summary>Переключение вкладки применяет её пути к панелям.</summary>
    [Fact]
    public void SelectTab_AppliesTabPaths()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);
        tabs.AddTab(l2, r2);

        tabs.SelectTab(0);

        Assert.Equal(0, tabs.ActiveIndex);
        Assert.Equal(l1, left.CurrentPath);
        Assert.Equal(r1, right.CurrentPath);
    }

    /// <summary>Вкладки независимы: навигация в одной не влияет на другие.</summary>
    [Fact]
    public void Tabs_AreIndependent()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);

        // На вкладке 0 переходим в другой каталог
        left.NavigateTo(r1); // левая панель теперь в r1
        tabs.CaptureActive();

        // Вкладка 1 имеет свои пути и не меняется
        tabs.AddTab(l2, r2);
        Assert.Equal(r1, tabs.Tabs[0].LeftPath); // зафиксировали изменение вкладки 0
        Assert.Equal(l2, tabs.Tabs[1].LeftPath);
        Assert.Equal(r2, tabs.Tabs[1].RightPath);
    }

    /// <summary>Закрытие вкладки уменьшает набор и корректирует активную.</summary>
    [Fact]
    public void CloseTab_RemovesAndAdjustsActive()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var l3 = MakeDir("l3"); var r3 = MakeDir("r3");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);
        tabs.AddTab(l2, r2);
        tabs.AddTab(l3, r3); // активна вкладка 2

        tabs.CloseTab(2); // закрыть активную

        Assert.Equal(2, tabs.Count);
        Assert.Equal(1, tabs.ActiveIndex);
        Assert.Equal(l2, left.CurrentPath); // применилась вкладка 1
    }

    /// <summary>Последнюю вкладку закрыть нельзя.</summary>
    [Fact]
    public void CloseTab_CannotCloseLastTab()
    {
        var l = MakeDir("l"); var r = MakeDir("r");
        var (left, right) = MakePanels(l, r);
        var tabs = new TabSetModel(left, right);

        tabs.CloseTab(0);

        Assert.Equal(1, tabs.Count);
        Assert.Equal(0, tabs.ActiveIndex);
    }

    /// <summary>Закрытие неактивной вкладки не меняет активную.</summary>
    [Fact]
    public void CloseTab_InactiveKeepsActive()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);
        tabs.AddTab(l2, r2); // активна 1

        tabs.CloseTab(0); // закрыть неактивную 0

        Assert.Equal(1, tabs.Count);
        Assert.Equal(0, tabs.ActiveIndex); // была 1, стала 0 (сдвиг)
    }

    /// <summary>CaptureActive обновляет активную вкладку текущим состоянием.</summary>
    [Fact]
    public void CaptureActive_UpdatesActiveTab()
    {
        var l = MakeDir("l"); var r = MakeDir("r");
        var sub = MakeDir("sub");
        var (left, right) = MakePanels(l, r);
        var tabs = new TabSetModel(left, right);

        left.NavigateTo(sub);
        tabs.CaptureActive();

        Assert.Equal(sub, tabs.Active.LeftPath);
    }

    /// <summary>NextTab/PreviousTab переключают вкладки по кругу.</summary>
    [Fact]
    public void NextAndPreviousTab_Cycle()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);
        tabs.AddTab(l2, r2);

        tabs.PreviousTab(); // с 1 на 0
        Assert.Equal(0, tabs.ActiveIndex);
        tabs.NextTab(); // с 0 на 1
        Assert.Equal(1, tabs.ActiveIndex);
        tabs.NextTab(); // с 1 по кругу на 0
        Assert.Equal(0, tabs.ActiveIndex);
    }

    /// <summary>Вкладки сериализуются в JSON и обратно (round-trip).</summary>
    [Fact]
    public void PanelTab_JsonRoundTrip()
    {
        var tab = new PanelTab
        {
            LeftPath = "/a",
            RightPath = "/b",
            LeftShowHidden = true,
            RightFilterMask = "*.txt",
        };
        var json = JsonSerializer.Serialize(new List<PanelTab> { tab });
        var restored = JsonSerializer.Deserialize<List<PanelTab>>(json)!;
        Assert.Single(restored);
        Assert.Equal("/a", restored[0].LeftPath);
        Assert.Equal("/b", restored[0].RightPath);
        Assert.True(restored[0].LeftShowHidden);
        Assert.Equal("*.txt", restored[0].RightFilterMask);
        Assert.Null(restored[0].LeftFilterMask);
    }

    /// <summary>RestoreTabs загружает сохранённые вкладки и применяет активную.</summary>
    [Fact]
    public void RestoreTabs_LoadsAndApplies()
    {
        var l1 = MakeDir("l1"); var r1 = MakeDir("r1");
        var l2 = MakeDir("l2"); var r2 = MakeDir("r2");
        var (left, right) = MakePanels(l1, r1);
        var tabs = new TabSetModel(left, right);

        tabs.RestoreTabs(
            [
                new PanelTab { LeftPath = l1, RightPath = r1 },
                new PanelTab { LeftPath = l2, RightPath = r2 },
            ],
            activeIndex: 1);

        Assert.Equal(2, tabs.Count);
        Assert.Equal(1, tabs.ActiveIndex);
        Assert.Equal(l2, left.CurrentPath);
        Assert.Equal(r2, right.CurrentPath);
    }

    /// <summary>Применение вкладки с несуществующим каталогом оставляет панель на месте.</summary>
    [Fact]
    public void Apply_MissingDirectory_KeepsCurrentPath()
    {
        var l = MakeDir("l"); var r = MakeDir("r");
        var (left, right) = MakePanels(l, r);
        var tabs = new TabSetModel(left, right);

        tabs.Apply(new PanelTab { LeftPath = Path.Combine(Root, "нет"), RightPath = r });

        Assert.Equal(l, left.CurrentPath); // осталась на месте
    }

    /// <summary>Тот же путь, но другой фильтр — список перестраивается под фильтр.</summary>
    [Fact]
    public void Apply_SamePathDifferentFilter_RefreshesList()
    {
        var dir = MakeDir("d");
        MakeFile(Path.Combine(dir, "a.txt"));
        MakeFile(Path.Combine(dir, "b.log"));
        var (left, right) = MakePanels(dir, dir);
        var tabs = new TabSetModel(left, right);

        // Панель уже в dir; применяем вкладку с тем же путём, но фильтром *.txt
        tabs.Apply(new PanelTab { LeftPath = dir, RightPath = dir, LeftFilterMask = "*.txt" });

        Assert.Equal("*.txt", left.FilterMask);
        Assert.Contains(left.Entries, e => e.Name == "a.txt");
        Assert.DoesNotContain(left.Entries, e => e.Name == "b.log");
    }
}