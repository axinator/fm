using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты OS-02 — payload-строк переноса во внешние приложения:
/// file-URI с процентным кодированием (RFC 3986), «text/uri-list»
/// (RFC 2483) и простой текстовый формат.
/// </summary>
public class ExternalDragDataTests
{
    // ==================== ToFileUri ====================

    [Fact]
    public void ToFileUri_PosixPath_ПростойПуть()
    {
        Assert.Equal("file:///home/user/a.txt", ExternalDragData.ToFileUri("/home/user/a.txt"));
    }

    [Fact]
    public void ToFileUri_WindowsPath_ДискИОбратныеСлэши()
    {
        Assert.Equal("file:///C:/dev/fm/a.txt", ExternalDragData.ToFileUri(@"C:\dev\fm\a.txt"));
    }

    [Fact]
    public void ToFileUri_ПробелыКодируются()
    {
        Assert.Equal("file:///home/user/a%20b.txt", ExternalDragData.ToFileUri("/home/user/a b.txt"));
    }

    [Fact]
    public void ToFileUri_ЮникодКодируетсяUtf8()
    {
        // «ф» (U+0444) в UTF-8 — D1 84
        Assert.Equal("file:///%D1%84.txt", ExternalDragData.ToFileUri("/ф.txt"));
    }

    [Fact]
    public void ToFileUri_СпециальныеСимволыКодируются()
    {
        Assert.Equal("file:///a%23b%25c.txt", ExternalDragData.ToFileUri("/a#b%c.txt"));
    }

    [Fact]
    public void ToFileUri_РазрешённыеСимволыНеКодируются()
    {
        const string path = "/home/u1/_-~a b!$&'()*+,;=@:c.txt";
        var uri = ExternalDragData.ToFileUri(path);
        // Пробел кодируется, остальные спецсимволы из unreserved/reserved-set остаются
        Assert.Contains("%20", uri);
        Assert.Contains("u1", uri);
        Assert.Contains("_-~", uri);
        Assert.EndsWith("c.txt", uri);
    }

    [Fact]
    public void ToFileUri_Pusto_БросаетArgumentException()
    {
        Assert.Throws<ArgumentException>(() => ExternalDragData.ToFileUri(""));
    }

    // ==================== BuildUriList ====================

    [Fact]
    public void BuildUriList_ОдинПуть_СтрокаURISplitCRLF()
    {
        var result = ExternalDragData.BuildUriList(["/a.txt"]);
        Assert.Equal("# FiFM\r\nfile:///a.txt\r\n", result);
    }

    [Fact]
    public void BuildUriList_НесколькоПутей_CRLFРазделитель()
    {
        var result = ExternalDragData.BuildUriList(["/a.txt", @"/b c.txt"]);
        var lines = result.Split("\r\n", StringSplitOptions.None);
        Assert.Equal("# FiFM", lines[0]);
        Assert.Equal("file:///a.txt", lines[1]);
        Assert.Equal("file:///b%20c.txt", lines[2]);
        Assert.Equal("", lines[3]); // завершающий CRLF
    }

    [Fact]
    public void BuildUriList_ПустыеПутиПропускаются()
    {
        var result = ExternalDragData.BuildUriList(["/a.txt", "", null!]);
        Assert.Equal("# FiFM\r\nfile:///a.txt\r\n", result);
    }

    [Fact]
    public void BuildUriList_Null_БросаетArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ExternalDragData.BuildUriList(null!));
    }

    // ==================== BuildPlainText ====================

    [Fact]
    public void BuildPlainText_СтрокиЧерезCRLF()
    {
        var result = ExternalDragData.BuildPlainText(["/a.txt", "/b.txt", ""]);
        Assert.Equal("/a.txt\r\n/b.txt", result);
    }

    [Fact]
    public void BuildPlainText_ПустойСписок_ПустаяСтрока()
    {
        Assert.Equal("", ExternalDragData.BuildPlainText([]));
    }

    // ==================== Контракт форматов ====================

    [Fact]
    public void UriListFormat_СоответствуетРфц2483()
    {
        Assert.Equal("text/uri-list", ExternalDragData.UriListFormat);
    }
}
