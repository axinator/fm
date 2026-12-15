using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты миниатюр 2.0 (PNL-15).</summary>
public sealed class MiniatureServiceTests
{
    private static byte[] PngHeader(int width, int height)
    {
        var data = new byte[24];
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        signature.CopyTo(data, 0);
        data[12] = (byte)'I';
        data[13] = (byte)'H';
        data[14] = (byte)'D';
        data[15] = (byte)'R';
        WriteBigEndian(data, 16, width);
        WriteBigEndian(data, 20, height);
        return data;
    }

    private static void WriteBigEndian(byte[] data, int offset, int value)
    {
        data[offset] = (byte)(value >> 24);
        data[offset + 1] = (byte)(value >> 16);
        data[offset + 2] = (byte)(value >> 8);
        data[offset + 3] = (byte)value;
    }

    [Theory]
    [InlineData("фото.png", true)]
    [InlineData("СНИМОК.JPEG", true)]
    [InlineData("рисунок.SVG", true)]
    [InlineData("текст.txt", false)]
    [InlineData("архив.zip", false)]
    [InlineData("без_расширения", false)]
    public void IsImage_ByExtension(string name, bool expected) =>
        Assert.Equal(expected, MiniatureTools.IsImage(name));

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void IsImage_Blank_Throws(string name) =>
        Assert.Throws<ArgumentException>(() => MiniatureTools.IsImage(name));

    [Fact]
    public void TryGetPngSize_ValidHeader_ReadsDimensions()
    {
        var data = PngHeader(1920, 1080);
        Assert.True(MiniatureTools.TryGetPngSize(data, out var width, out var height));
        Assert.Equal(1920, width);
        Assert.Equal(1080, height);
    }

    [Fact]
    public void TryGetPngSize_TooShort_False() =>
        Assert.False(MiniatureTools.TryGetPngSize(new byte[10], out _, out _));

    [Fact]
    public void TryGetPngSize_NotPng_False()
    {
        var data = new byte[32]; // «JPEG…» — не PNG
        Assert.False(MiniatureTools.TryGetPngSize(data, out _, out _));
    }

    [Fact]
    public void TryGetPngSize_ZeroSize_False()
    {
        var data = PngHeader(0, 5);
        Assert.False(MiniatureTools.TryGetPngSize(data, out _, out _));
    }

    [Fact]
    public void Cache_SetGet_Roundtrip()
    {
        var cache = new MiniatureCache();
        var when = DateTime.UtcNow;
        cache.Set("/work/a.png", [1, 2, 3], when);
        Assert.NotNull(cache.TryGet("/work/a.png", when));
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Cache_ModifiedSource_Invalidates()
    {
        var cache = new MiniatureCache();
        var old = DateTime.UtcNow.AddHours(-2);
        cache.Set("/work/a.png", [1], old);
        Assert.Null(cache.TryGet("/work/a.png", DateTime.UtcNow));
        Assert.Equal(0, cache.Count);
    }

    [Fact]
    public void Cache_Overflow_EvictsLeastRecentlyUsed()
    {
        var cache = new MiniatureCache(2);
        var when = DateTime.UtcNow;
        cache.Set("/a", [1], when);
        cache.Set("/b", [2], when);
        // Обращение к «/a» делает «/b» кандидатом на вытеснение
        Assert.NotNull(cache.TryGet("/a", when));
        cache.Set("/c", [3], when);
        Assert.Null(cache.TryGet("/b", when));
        Assert.NotNull(cache.TryGet("/a", when));
        Assert.NotNull(cache.TryGet("/c", when));
        Assert.Equal(2, cache.Count);
    }

    [Fact]
    public void Cache_SetReplacesExisting()
    {
        var cache = new MiniatureCache();
        var when = DateTime.UtcNow;
        cache.Set("/a", [1], when);
        cache.Set("/a", [2, 2], when);
        Assert.Equal(1, cache.Count);
        Assert.Equal([2, 2], cache.TryGet("/a", when));
    }

    [Fact]
    public void Cache_Invalidate_RemovesEntry()
    {
        var cache = new MiniatureCache();
        cache.Set("/a", [1], DateTime.UtcNow);
        Assert.True(cache.Invalidate("/a"));
        Assert.False(cache.Invalidate("/a"));
    }

    [Fact]
    public void Cache_ZeroCapacity_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new MiniatureCache(0));
}