using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты синхронной навигации панелей (PNL-09).</summary>
public sealed class SyncNavigationTests
{
    [Fact]
    public void Resolve_Off_ReturnsNull()
        => Assert.Null(SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Off, "/w/a", "/w/b", "/w/x"));

    [Fact]
    public void Resolve_SamePath_ReturnsNull()
        => Assert.Null(SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Mirror, "/w/a", "/w/a", "/w/x"));

    [Fact]
    public void Resolve_Mirror_SamePath()
        => Assert.Equal("/w/b", SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Mirror, "/w/a", "/w/b", "/w/x"));

    [Fact]
    public void Resolve_Relative_TailAfterCommonPrefix()
    {
        // Были /work/проект, стали /work/проект/модули → хвост «модули»
        var result = SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Relative, "/work/проект", "/work/проект/модули", "/other");
        Assert.Equal("/other/модули", result);
    }

    [Fact]
    public void Resolve_Relative_MoveWithinSameBase_MirrorsName()
    {
        // /work/а → /work/б: общий префикс /work, хвост «б» — вторая панель повторяет перемещение
        Assert.Equal("/other/б", SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Relative, "/work/а", "/work/б", "/other"));
    }

    [Fact]
    public void Resolve_Relative_NavigatingUp_TailEmpty()
    {
        // /work/а/б → /work/а: хвост пуст (новый путь — префикс старого) → null
        Assert.Null(SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Relative, "/work/а/б", "/work/а", "/other"));
    }

    [Fact]
    public void Resolve_Relative_OtherPanelRoot_KeepsRoot()
    {
        var result = SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Relative, "/a/д1/д2", "/a/д1/д3", "C:\\");
        Assert.Equal("C:/д3", result);
    }

    [Fact]
    public void Resolve_NullArgs_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Mirror, null!, "/b", "/x"));
        Assert.Throws<ArgumentNullException>(() => SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Mirror, "/a", null!, "/x"));
        Assert.Throws<ArgumentNullException>(() => SyncNavigation.Resolve(SyncNavigation.SyncNavMode.Mirror, "/a", "/b", null!));
    }
}