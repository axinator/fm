using System.Text;
using FiFM.Core;
using Xunit;

namespace FiFM.Core.Tests;

/// <summary>Тесты разбора метаданных аудио (VIEW-06).</summary>
public class AudioMetaParserTests
{
    /// <summary>Минимальный WAV: 1 сек, 44100 Гц, моно, 16 бит.</summary>
    private static byte[] MakeWav(int sampleRate = 44100, int channels = 2, int bitDepth = 16, int dataBytes = 44100 * 2 * 1)
    {
        using var ms = new MemoryStream();
        void W(string s) { var b = Encoding.ASCII.GetBytes(s); ms.Write(b); }
        void U32(uint v) { ms.Write(BitConverter.GetBytes(v)); }
        void U16(ushort v) { ms.Write(BitConverter.GetBytes(v)); }

        W("RIFF"); U32((uint)(36 + dataBytes)); W("WAVE");
        W("fmt "); U32(16); U16(1); U16((ushort)channels); U32((uint)sampleRate);
        U32((uint)(sampleRate * channels * bitDepth / 8)); U16((ushort)(channels * bitDepth / 8)); U16((ushort)bitDepth);
        W("data"); U32((uint)dataBytes);
        ms.Write(new byte[dataBytes]);
        return ms.ToArray();
    }

    /// <summary>Минимальный MP3-кадр MPEG1 Layer3, 128 кбит/с, 44100 Гц, stereo.</summary>
    private static byte[] MakeMp3Frame(int seconds = 1)
    {
        // Заголовок: 0xFF 0xFB (MPEG1, Layer3, без CRC), bitrate 128k = index 1001,
        // samplerate 44100 = index 00, каналы stereo = 00
        // bits: AAAAAAAA AAABBCCD EEEEFFGH IIJJKLMM
        // A=11 (sync), B=11 (MPEG1), C=01 (Layer3), D=1 (no CRC)
        // E=1001 (bitrate), F=00 (samplerate), G=0 (padding), H=1? — Channel mode 00 (stereo)
        // соберём как два big-endianushort:
        // h1 = 0xFFFBE090: sync + MPEG1 + Layer3 + no CRC + bitrate 128k (1001) + 44100 (00) + stereo (00)
        var header = 0xFFFB9000u; // sync + MPEG1 + LayerIII + noCRC + 128k(1001) + 44100(00) + stereo(00)
        var frame = new byte[4 + 417]; // кадр ~417 байт при 128kbps/44100
        frame[0] = (byte)(header >> 24);
        frame[1] = (byte)((header >> 16) & 0xFF);
        frame[2] = (byte)((header >> 8) & 0xFF);
        frame[3] = (byte)(header & 0xFF);
        var frameBytes = new List<byte>(417);
        frameBytes.AddRange(frame);
        // сколько кадров нужно на seconds секунд: длительность кадра = 1152 семплов
        var samplesPerFrame = 1152;
        var frames = Math.Max(1, seconds * 44100 / samplesPerFrame);
        var audio = new List<byte>(417 * frames);
        for (var i = 0; i < frames; i++) audio.AddRange(frameBytes);
        return audio.ToArray();
    }

    [Fact]
    public void DetectFormat_Wav()
    {
        Assert.Equal(AudioFormat.Wav, AudioMetaParser.DetectFormat(MakeWav()));
    }

    [Fact]
    public void DetectFormat_Mp3_Sync()
    {
        var data = MakeMp3Frame();
        Assert.Equal(AudioFormat.Mp3, AudioMetaParser.DetectFormat(data));
    }

    [Fact]
    public void DetectFormat_Flac()
    {
        var data = Encoding.ASCII.GetBytes("fLaC....");
        Assert.Equal(AudioFormat.Flac, AudioMetaParser.DetectFormat(data));
    }

    [Fact]
    public void DetectFormat_Unknown()
    {
        Assert.Equal(AudioFormat.Unknown, AudioMetaParser.DetectFormat(Encoding.ASCII.GetBytes("nope")));
    }

    [Fact]
    public void ParseWav_Basics()
    {
        // 2 секунды stereo 16 бит: 48000 * 2 канала * 2 байта * 2 сек
        var info = AudioMetaParser.ParseWav(MakeWav(sampleRate: 48000, channels: 2, bitDepth: 16, dataBytes: 48000 * 2 * 2 * 2));
        Assert.Equal(48000, info.SampleRateHz);
        Assert.Equal(2, info.Channels);
        Assert.Equal(16, info.BitDepth);
        Assert.Equal(2.0, info.DurationSeconds, 3);
    }

    [Fact]
    public void ParseWav_Mono()
    {
        var info = AudioMetaParser.ParseWav(MakeWav(sampleRate: 22050, channels: 1, bitDepth: 8, dataBytes: 22050));
        Assert.Equal(1, info.Channels);
        Assert.Equal(8, info.BitDepth);
        Assert.Equal(1.0, info.DurationSeconds, 3);
    }

    [Fact]
    public void ParseWav_NotWav_Throws()
    {
        Assert.Throws<FormatException>(() => AudioMetaParser.ParseWav(Encoding.ASCII.GetBytes("RIFFxxNO")));
    }

    [Fact]
    public void ParseMp3_128kbps()
    {
        var info = AudioMetaParser.ParseMp3(MakeMp3Frame(seconds: 2));
        Assert.Equal(44100, info.SampleRateHz);
        Assert.Equal(2, info.Channels);
        // 2 сек при 128 кбит/с ≈ 2.0 (±1 кадр)
        Assert.InRange(info.DurationSeconds, 1.9, 2.1);
    }

    [Fact]
    public void ParseMp3_WithId3Tag()
    {
        var body = MakeMp3Frame(seconds: 1);
        // ID3v2: «ID3» + флаги + synchsafe размер = 0
        var tag = new byte[10];
        Encoding.ASCII.GetBytes("ID3").CopyTo(tag, 0);
        var combined = new byte[tag.Length + body.Length];
        tag.CopyTo(combined, 0);
        body.CopyTo(combined, tag.Length);
        var info = AudioMetaParser.ParseMp3(combined);
        Assert.Equal(44100, info.SampleRateHz);
    }

    [Fact]
    public void Parse_Mp3_Routes()
    {
        var info = AudioMetaParser.Parse(MakeMp3Frame());
        Assert.Equal(AudioFormat.Mp3, info.Format);
    }

    [Fact]
    public void Parse_Unknown_EmptyInfo()
    {
        var info = AudioMetaParser.Parse(Encoding.ASCII.GetBytes("garbage"));
        Assert.Equal(AudioFormat.Unknown, info.Format);
        Assert.Equal(0, info.SampleRateHz);
    }

    [Fact]
    public void ParseMp3_NoFrame_ReturnsZeros()
    {
        var data = Encoding.ASCII.GetBytes("no sync bytes here at all...");
        var info = AudioMetaParser.ParseMp3(data);
        Assert.Equal(AudioFormat.Mp3, info.Format);
        Assert.Equal(0, info.SampleRateHz);
    }
}
