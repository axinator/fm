using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты истории навигации: назад/вперёд, сброс вперёд при новой навигации,
/// ошибки при пустой истории.
/// </summary>
public class NavigationHistoryTests
{
    /// <summary>После навигации текущий путь обновляется.</summary>
    [Fact]
    public void Navigate_SetsCurrentPath()
    {
        var h = new NavigationHistory();
        h.Navigate("/a");
        Assert.Equal("/a", h.Current);
    }

    /// <summary>Первый переход не создаёт историю назад.</summary>
    [Fact]
    public void FirstNavigate_NoBackHistory()
    {
        var h = new NavigationHistory();
        h.Navigate("/a");
        Assert.False(h.CanGoBack);
    }

    /// <summary>Второй переход сохраняет предыдущий каталог в истории назад.</summary>
    [Fact]
    public void SecondNavigate_EnablesBack()
    {
        var h = new NavigationHistory();
        h.Navigate("/a");
        h.Navigate("/b");
        Assert.True(h.CanGoBack);
        Assert.Equal("/a", h.GoBack());
    }

    /// <summary>После «назад» становится доступным «вперёд».</summary>
    [Fact]
    public void GoBack_EnablesForward()
    {
        var h = new NavigationHistory();
        h.Navigate("/a");
        h.Navigate("/b");
        h.GoBack();
        Assert.True(h.CanGoForward);
        Assert.Equal("/b", h.GoForward());
    }

    /// <summary>Новая навигация после «назад» очищает историю «вперёд».</summary>
    [Fact]
    public void NewNavigate_ClearsForwardHistory()
    {
        var h = new NavigationHistory();
        h.Navigate("/a");
        h.Navigate("/b");
        h.GoBack();
        h.Navigate("/c");
        Assert.False(h.CanGoForward);
    }

    /// <summary>«Назад» без истории выбрасывает InvalidOperationException.</summary>
    [Fact]
    public void GoBack_EmptyHistory_Throws()
    {
        var h = new NavigationHistory();
        Assert.Throws<InvalidOperationException>(() => h.GoBack());
    }

    /// <summary>«Вперёд» без истории выбрасывает InvalidOperationException.</summary>
    [Fact]
    public void GoForward_EmptyHistory_Throws()
    {
        var h = new NavigationHistory();
        Assert.Throws<InvalidOperationException>(() => h.GoForward());
    }
}
