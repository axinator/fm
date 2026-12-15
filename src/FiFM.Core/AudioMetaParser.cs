using System.Buffers.Binary;
using System.Text;

namespace FiFM.Core;

/// <summary>Формат аудиофайла (VIEW-06).</summary>
public enum AudioFormat { Unknown, Wav, Mp3, Flac, Ogg }

/// <summary>Сведения об аудиофайле (VIEW-06).</summary>
/// <param name="Format">Определённый формат.</param>
/// <param name="SampleRateHz">Частота дискретизации (0 если неизвестна).</param>
/// <param name="Channels">Число каналов (0 если неизвестно).</param>
/// <param name="BitDepth">Разрядность (WAV; 0 если неизвестна).</param>
/// <param name="DurationSeconds">Длительность в секундах (0 если неизвестна).</param>
public sealed record AudioInfo(AudioFormat Format, int SampleRateHz, int Channels, int BitDepth, double DurationSeconds);

/// <summary>
/// Разбор метаданных аудиофайлов (VIEW-06): WAV (RIFF) и MP3 (по первому
/// кадру). Только заголовки, без декодирования.
/// </summary>
public static class AudioMetaParser
{
    /// <summary>Определяет формат аудиофайла по первым байтам.</summary>
    public static AudioFormat DetectFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 12 && Encoding.ASCII.GetString(data[..4]) == "RIFF"
            && Encoding.ASCII.GetString(data[8..12]) == "WAVE")
            return AudioFormat.Wav;
        // ID3v2-тег или кадр с заголовком синхронизации 0xFFEx
        if (data.Length >= 3 && Encoding.ASCII.GetString(data[..3]) == "ID3")
            return AudioFormat.Mp3;
        if (data.Length >= 2 && data[0] == 0xFF && (data[1] & 0xE0) == 0xE0)
            return AudioFormat.Mp3;
        if (data.Length >= 4 && Encoding.ASCII.GetString(data[..4]) == "fLaC")
            return AudioFormat.Flac;
        if (data.Length >= 4 && Encoding.ASCII.GetString(data[..4]) == "OggS")
            return AudioFormat.Ogg;
        return AudioFormat.Unknown;
    }

    /// <summary>Разбирает WAV-файл (RIFF/fmt /data).</summary>
    public static AudioInfo ParseWav(ReadOnlySpan<byte> data)
    {
        if (DetectFormat(data) != AudioFormat.Wav)
            throw new FormatException("Не WAV-данные");

        var sampleRate = 0;
        var channels = 0;
        var bitDepth = 0;
        var byteRate = 0;
        var dataLength = 0;
        var pos = 12; // после RIFF + размер + WAVE

        while (pos + 8 <= data.Length)
        {
            var chunkId = Encoding.ASCII.GetString(data.Slice(pos, 4));
            var chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(pos + 4, 4));
            var body = pos + 8;
            if (chunkId == "fmt " && chunkSize >= 16 && body + 16 <= data.Length)
            {
                channels = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(body + 2, 2));
                sampleRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(body + 4, 4));
                byteRate = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(body + 8, 4));
                bitDepth = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(body + 14, 2));
            }
            else if (chunkId == "data")
            {
                dataLength = (int)Math.Min(chunkSize, data.Length - body);
            }
            pos = body + (int)chunkSize + (int)(chunkSize % 2); // выравнивание по 2
        }

        var duration = byteRate > 0 ? (double)dataLength / byteRate : 0;
        return new AudioInfo(AudioFormat.Wav, sampleRate, channels, bitDepth, duration);
    }

    /// <summary>
    /// Разбирает MP3: пропускает ID3v2-тег, читает заголовок первого кадра
    /// (bitrate/samplerate/каналы) и оценивает длительность по среднему
    /// битрейту.
    /// </summary>
    public static AudioInfo ParseMp3(ReadOnlySpan<byte> data)
    {
        var pos = 0;
        // ID3v2: 10-байтовый заголовок + размер тега (synchsafe)
        if (data.Length >= 10 && Encoding.ASCII.GetString(data[..3]) == "ID3")
        {
            var size = (data[6] << 21) | (data[7] << 14) | (data[8] << 7) | data[9];
            pos = Math.Min(10 + size, data.Length);
        }

        // Поиск кадра с заголовком синхронизации
        while (pos + 4 <= data.Length)
        {
            if (data[pos] == 0xFF && (data[pos + 1] & 0xE0) == 0xE0)
                break;
            pos++;
        }
        if (pos + 4 > data.Length)
            return new AudioInfo(AudioFormat.Mp3, 0, 0, 0, 0);

        // 32-битный заголовок кадра (big-endian)
        var header = BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4));
        var versionBits = (int)((header >> 19) & 0x03); // 11=MPEG1, 10=MPEG2, 00=MPEG2.5
        var layerBits = (int)((header >> 17) & 0x03);   // 01=Layer III
        var bitrateIndex = (int)((header >> 12) & 0x0F);
        var sampleIndex = (int)((header >> 10) & 0x03);
        var channelMode = (int)((header >> 6) & 0x03);  // 11=mono, иначе stereo
        var channels = channelMode == 3 ? 1 : 2;

        var bitrate = GetMp3Bitrate(versionBits, layerBits, bitrateIndex);
        var sampleRate = GetMp3SampleRate(versionBits, sampleIndex);
        if (bitrate <= 0)
            return new AudioInfo(AudioFormat.Mp3, sampleRate, channels, 0, 0);

        // Длительность: (размер − ID3) * 8 / битрейт
        var audioBytes = data.Length - pos;
        var duration = (double)audioBytes * 8.0 / (bitrate * 1000.0);
        return new AudioInfo(AudioFormat.Mp3, sampleRate, channels, 0, duration);
    }

    /// <summary>Универсальный разбор: WAV/MP3, прочие форматы — заглушка.</summary>
    public static AudioInfo Parse(ReadOnlySpan<byte> data)
    {
        var format = DetectFormat(data);
        return format switch
        {
            AudioFormat.Wav => ParseWav(data),
            AudioFormat.Mp3 => ParseMp3(data),
            AudioFormat.Flac or AudioFormat.Ogg => new AudioInfo(format, 0, 0, 0, 0),
            _ => new AudioInfo(AudioFormat.Unknown, 0, 0, 0, 0),
        };
    }

    private static int GetMp3Bitrate(int versionBits, int layerBits, int index)
    {
        if (index is 0 or 15) return 0;
        // Таблицы битрейта кбит/с для Layer III
        if (versionBits == 3 && layerBits == 1) // MPEG1 Layer3
        {
            int[] table = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
            return table[index];
        }
        if ((versionBits == 2 || versionBits == 0) && layerBits == 1) // MPEG2/2.5 Layer3
        {
            int[] table = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];
            return table[index];
        }
        return 0;
    }

    private static int GetMp3SampleRate(int versionBits, int index)
    {
        if (index is 3) return 0; // зарезервированный индекс
        int[] mpeg1 = [44100, 48000, 32000, 0];
        int[] mpeg2 = [22050, 24000, 16000, 0];
        int[] mpeg25 = [11025, 12000, 8000, 0];
        return versionBits switch
        {
            3 => mpeg1[index],
            2 => mpeg2[index],
            0 => mpeg25[index],
            _ => 0,
        };
    }
}