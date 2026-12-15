using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты хекс-редактирования (VIEW-02).</summary>
public class HexEditTests
{
    [Fact]
    public void Parse_SimpleBytes()
    {
        Assert.Equal(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }, HexEdit.Parse("DEADBEEF"));
    }

    [Fact]
    public void Parse_SpacesIgnored()
    {
        Assert.Equal(new byte[] { 1, 2, 3 }, HexEdit.Parse("01 02 03"));
    }

    [Fact]
    public void Parse_MixedCase()
    {
        Assert.Equal(new byte[] { 0xAB, 0xCD }, HexEdit.Parse("aB cD"));
    }

    [Fact]
    public void Parse_OddDigits_Throws()
    {
        var ex = Assert.Throws<FormatException>(() => HexEdit.Parse("ABC"));
        Assert.Contains("нечётное", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Parse_NonHexChar_Throws()
    {
        Assert.Throws<FormatException>(() => HexEdit.Parse("0Z12"));
    }

    [Fact]
    public void TryParse_Failure_ReturnsError()
    {
        Assert.False(HexEdit.TryParse("GG", out var bytes, out var error));
        Assert.Empty(bytes);
        Assert.NotNull(error);
    }

    [Fact]
    public void TryParse_Success_NullError()
    {
        Assert.True(HexEdit.TryParse("FF", out var bytes, out var error));
        Assert.Single(bytes);
        Assert.Equal(0xFF, bytes[0]);
        Assert.Null(error);
    }

    [Fact]
    public void Format_UppercaseAndLines()
    {
        var bytes = new byte[20];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)i;
        var text = HexEdit.Format(bytes);
        var lines = text.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("00 01 02", lines[0], StringComparison.Ordinal);
        Assert.Contains("0F", lines[0], StringComparison.Ordinal);
        Assert.StartsWith("10", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Format_Empty_EmptyString()
    {
        Assert.Equal(string.Empty, HexEdit.Format([]));
    }

    [Fact]
    public void SetByte_Replaces()
    {
        var data = new byte[] { 1, 2, 3 };
        HexEdit.SetByte(data, 1, 0xAA);
        Assert.Equal(new byte[] { 1, 0xAA, 3 }, data);
    }

    [Fact]
    public void SetByte_OutOfRange_Throws()
    {
        var data = new byte[2];
        Assert.Throws<ArgumentOutOfRangeException>(() => HexEdit.SetByte(data, 2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HexEdit.SetByte(data, -1, 1));
    }

    [Fact]
    public void Insert_ShiftsTail()
    {
        var data = new byte[] { 1, 2, 3 };
        var result = HexEdit.Insert(data, 1, new byte[] { 9, 8 });
        Assert.Equal(new byte[] { 1, 9, 8, 2, 3 }, result);
        Assert.Equal(new byte[] { 1, 2, 3 }, data); // исходный не изменён
    }

    [Fact]
    public void Insert_Empty_Clone()
    {
        var data = new byte[] { 1 };
        var result = HexEdit.Insert(data, 0, []);
        Assert.Equal(new byte[] { 1 }, result);
        Assert.NotSame(data, result);
    }

    [Fact]
    public void Insert_OutOfRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HexEdit.Insert(new byte[2], 3, new byte[1]));
    }

    [Fact]
    public void Delete_RemovesRange()
    {
        var data = new byte[] { 1, 2, 3, 4, 5 };
        var result = HexEdit.Delete(data, 1, 2);
        Assert.Equal(new byte[] { 1, 4, 5 }, result);
    }

    [Fact]
    public void Delete_OutOfRange_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => HexEdit.Delete(new byte[3], 2, 2));
    }

    [Fact]
    public void ParseRoundtrip_FormatParse()
    {
        var original = new byte[] { 0, 15, 16, 255, 128 };
        var text = HexEdit.Format(original, perLine: 16);
        Assert.Equal(original, HexEdit.Parse(text));
    }

    [Fact]
    public void NullInput_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => HexEdit.Parse(null!));
    }
}
