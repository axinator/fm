using FiFM.Core;

namespace FiFM.Core.Tests;

/// <summary>
/// Тесты VIEW-03: детекция переводов строк (CRLF/LF/CR/Mixed/None),
/// преобразование к целевому виду и человекочитаемое описание.
/// </summary>
public class EolDetectorTests
{
    /// <summary>Только CRLF — Windows-стиль.</summary>
    [Fact]
    public void Detect_Crlf()
    {
        Assert.Equal(EolKind.Crlf, EolDetector.Detect("a\r\nb\r\nc"));
    }

    /// <summary>Только LF — Unix-стиль.</summary>
    [Fact]
    public void Detect_Lf()
    {
        Assert.Equal(EolKind.Lf, EolDetector.Detect("a\nb\nc"));
    }

    /// <summary>Только CR — старый Mac-стиль.</summary>
    [Fact]
    public void Detect_Cr()
    {
        Assert.Equal(EolKind.Cr, EolDetector.Detect("a\rb\rc"));
    }

    /// <summary>Смешанные CRLF и LF — Mixed.</summary>
    [Fact]
    public void Detect_Mixed_CrlfAndLf()
    {
        Assert.Equal(EolKind.Mixed, EolDetector.Detect("a\r\nb\nc"));
    }

    /// <summary>LF в конце CRLF-файла — Mixed.</summary>
    [Fact]
    public void Detect_Mixed_LfAfterCrlf()
    {
        Assert.Equal(EolKind.Mixed, EolDetector.Detect("a\r\n\n"));
    }

    /// <summary>Без переводов строк — None.</summary>
    [Fact]
    public void Detect_None()
    {
        Assert.Equal(EolKind.None, EolDetector.Detect("abc"));
        Assert.Equal(EolKind.None, EolDetector.Detect(""));
    }

    /// <summary>Convert в CRLF: все переводы становятся \r\n.</summary>
    [Fact]
    public void Convert_ToCrlf()
    {
        Assert.Equal("a\r\nb\r\nc\r\nd", EolDetector.Convert("a\nb\r\nc\rd", EolKind.Crlf));
    }

    /// <summary>Convert в LF: CRLF и CR нормализуются к \n.</summary>
    [Fact]
    public void Convert_ToLf()
    {
        Assert.Equal("a\nb\nc\nd", EolDetector.Convert("a\r\nb\rc\nd", EolKind.Lf));
    }

    /// <summary>Convert в CR: все переводы становятся \r.</summary>
    [Fact]
    public void Convert_ToCr()
    {
        Assert.Equal("a\rb\rc", EolDetector.Convert("a\nb\r\nc", EolKind.Cr));
    }

    /// <summary>Контент (без переводов) не меняется при конвертации.</summary>
    [Fact]
    public void Convert_PreservesContent()
    {
        var text = "привет\nмир\r\nтест";
        foreach (var target in new[] { EolKind.Crlf, EolKind.Lf, EolKind.Cr })
        {
            var converted = EolDetector.Convert(text, target);
            Assert.Equal("приветмиртест", converted.Replace("\r", "").Replace("\n", ""));
        }
    }

    /// <summary>Describe возвращает понятные подписи.</summary>
    [Fact]
    public void Describe_HumanReadable()
    {
        Assert.Contains("CRLF", EolDetector.Describe(EolKind.Crlf));
        Assert.Contains("LF", EolDetector.Describe(EolKind.Lf));
        Assert.Equal("CR (Mac)", EolDetector.Describe(EolKind.Cr));
        Assert.Equal("смешанные", EolDetector.Describe(EolKind.Mixed));
        Assert.Equal("нет", EolDetector.Describe(EolKind.None));
    }
}