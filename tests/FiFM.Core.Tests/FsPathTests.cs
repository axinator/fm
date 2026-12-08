using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты типа пути FsPath (VFS-04): combine/parent/name/extension,
/// нормализация «.»/«..» (защита от zip-slip), абсолютность, сравнение.
/// </summary>
public class FsPathTests
{
    [Fact]
    public void Combine_Сегменты_СклеиваютсяЧерезСлэш()
    {
        var p = new FsPath("/home/user").Combine("docs").Combine("file.txt");
        Assert.Equal("/home/user/docs/file.txt", p.Value);
    }

    [Fact]
    public void Combine_АбсолютныйЗаменяетБазовый()
    {
        var p = new FsPath("/home").Combine(new FsPath("/etc/passwd"));
        Assert.Equal("/etc/passwd", p.Value);
    }

    [Fact]
    public void Parent_ПоднимаетсяИОстанавливаетсяНаКорне()
    {
        Assert.Equal("/home/user", new FsPath("/home/user/docs").Parent.Value);
        Assert.Equal("/", new FsPath("/").Parent.Value);
        Assert.Equal("/", new FsPath("/home").Parent.Value);
        // «..» выше корня не выходит за корень
        Assert.Equal("/", new FsPath("/..").Normalize().Value);
    }

    [Fact]
    public void Name_ИExtension_ПоследнийСегмент()
    {
        var p = new FsPath("/docs/report.TXT");
        Assert.Equal("report.TXT", p.Name);
        Assert.Equal(".TXT", p.Extension);
        Assert.Equal(string.Empty, new FsPath("/noext").Extension);
    }

    [Fact]
    public void Normalize_СхлопываетТочкиИСлэши()
    {
        Assert.Equal("/a/b/c", new FsPath("/a/./b//c/").Normalize().Value);
        Assert.Equal("/a/c", new FsPath("/a/b/../c").Normalize().Value);
        // Относительный путь тоже схлопывается (семантика GetFullPath), но не уходит выше старта
        Assert.Equal("b", new FsPath("a/../b").Normalize().Value);
        Assert.Equal("../b", new FsPath("../b").Normalize().Value);
        // Выход за корень отсечён (защита от zip-slip)
        Assert.Equal("/b", new FsPath("/../b").Normalize().Value);
    }

    [Fact]
    public void Normalize_ДискWindowsСохраняется()
    {
        Assert.Equal("C:/b", new FsPath(@"C:\a\..\b").Normalize().Value);
        Assert.Equal("C:/", new FsPath(@"C:\").Normalize().Value);
    }

    [Fact]
    public void IsAbsolute_ОпределяетКорни()
    {
        Assert.True(new FsPath("/usr/bin").IsAbsolute);
        Assert.True(new FsPath(@"C:\Users").IsAbsolute);
        Assert.False(new FsPath("relative/path").IsAbsolute);
        Assert.False(new FsPath("").IsAbsolute);
    }

    [Fact]
    public void IsUnder_ВложенностьПроверяетсяЛексически()
    {
        var dir = new FsPath("/home/user");
        Assert.True(FsPath.IsUnder(new FsPath("/home/user/file.txt"), dir));
        Assert.True(FsPath.IsUnder(new FsPath("/home/user/docs/a.txt"), dir));
        Assert.True(FsPath.IsUnder(dir, dir)); // совпадение — «внутри»
        Assert.False(FsPath.IsUnder(new FsPath("/home/other"), dir));
        Assert.False(FsPath.IsUnder(new FsPath("/home/usr"), dir)); // префикс-обман
    }

    [Fact]
    public void РавенствоИПорядок_УчитываютРегистр()
    {
        Assert.Equal(new FsPath("/A"), new FsPath("/A"));
        Assert.NotEqual(new FsPath("/a"), new FsPath("/A"));
        Assert.True(new FsPath("/a").CompareTo(new FsPath("/b")) < 0);
    }

    [Fact]
    public void ПустойПуть_Безопасен()
    {
        var p = new FsPath((string?)null);
        Assert.True(p.IsEmpty);
        Assert.True(p.IsRelative);
        Assert.Equal(string.Empty, p.Name);
        Assert.Equal("/", p.Parent.Value); // родитель пустого — корень
    }

    [Fact]
    public void ImplicitToString_СовместимостьСоСлоемUI()
    {
        FsPath p = new("/docs/a.txt");
        string s = p; // неявное приведение
        Assert.Equal("/docs/a.txt", s);
    }
}