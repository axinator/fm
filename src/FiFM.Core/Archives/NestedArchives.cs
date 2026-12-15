using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;
using SharpCompressionMode = SharpCompress.Compressors.CompressionMode;

namespace FiFM.Core.Archives;

/// <summary>Формат вложенного архива, определённый по сигнатуре потока.</summary>
public enum NestedArchiveFormat
{
    Zip,
    Gzip,
    Tar,
    SevenZip,
    Rar,
    BZip2,
    Xz,
    Zstd,
}

/// <summary>
/// VFS-06: разбор вложенных архивов из потока (запись внешнего архива) —
/// без создания временных файлов. Формат определяется по магическим байтам;
/// составные .tar.gz/.tar.bz2/.tar.xz распознаются как tar внутри сжатия.
/// Все возвращаемые потоки — автономные <see cref="MemoryStream"/>.
/// </summary>
public static class NestedArchives
{
    /// <summary>Максимальная глубина вложенности (архивов внутри архивов).</summary>
    public const int MaxDepth = 5;

    /// <summary>Проверяет, является ли поток поддерживаемым архивом (по сигнатуре).</summary>
    public static bool IsArchiveStream(Stream stream) => DetectFormat(stream) is not null;

    /// <summary>Определяет формат потока по сигнатуре; позиция восстанавливается.</summary>
    public static NestedArchiveFormat? DetectFormat(Stream stream)
    {
        if (!stream.CanSeek) return null;
        var origin = stream.Position;
        var buffer = new byte[262];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer.AsSpan(read));
            if (n <= 0) break;
            read += n;
        }

        stream.Position = origin;
        return DetectFormat(buffer.AsSpan(0, read));
    }

    /// <summary>Определяет формат по beginning-байтам (не более 262).</summary>
    private static NestedArchiveFormat? DetectFormat(ReadOnlySpan<byte> head)
    {
        if (head.Length >= 4 && head[..4].SequenceEqual(ZipMagic)) return NestedArchiveFormat.Zip;
        if (head.Length >= 2 && head[..2].SequenceEqual(GzipMagic)) return NestedArchiveFormat.Gzip;
        if (head.Length >= 6 && head[..6].SequenceEqual(SevenZipMagic)) return NestedArchiveFormat.SevenZip;
        if (head.Length >= 5 && head[..5].SequenceEqual(RarMagic)) return NestedArchiveFormat.Rar;
        if (head.Length >= 4 && head[..4].SequenceEqual(ZstdMagic)) return NestedArchiveFormat.Zstd;
        if (head.Length >= 3 && head[..3].SequenceEqual(BZip2Magic)) return NestedArchiveFormat.BZip2;
        if (head.Length >= 6 && head[..6].SequenceEqual(XzMagic)) return NestedArchiveFormat.Xz;
        if (head.Length >= 262 && head.Slice(257, 5).SequenceEqual(UstarMagic)) return NestedArchiveFormat.Tar;
        return null;
    }

    private static readonly byte[] ZipMagic = { 0x50, 0x4B, 0x03, 0x04 };
    private static readonly byte[] GzipMagic = { 0x1F, 0x8B };
    private static readonly byte[] SevenZipMagic = { 0x37, 0x7E, 0xBC, 0xAF, 0x27, 0x1C };
    private static readonly byte[] RarMagic = { 0x52, 0x61, 0x72, 0x21, 0x1A };
    private static readonly byte[] ZstdMagic = { 0x28, 0xB5, 0x2F, 0xFD };
    private static readonly byte[] BZip2Magic = { 0x42, 0x5A, 0x68 };
    private static readonly byte[] XzMagic = { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00 };
    private static readonly byte[] UstarMagic = { 0x75, 0x73, 0x74, 0x61, 0x72 };

    /// <summary>
    /// Листинг архива в потоке. <paramref name="displayName"/> — имя записи-источника
    /// (для однофайловых форматов gzip/bz2/xz/zst из него выводится имя файла).
    /// Составные tar-во-сжатии возвращают записи tar.
    /// </summary>
    public static IReadOnlyList<ArchiveEntry> List(Stream stream, string displayName)
    {
        var format = DetectFormat(stream) ?? throw new InvalidDataException(
            $"Поток не является поддерживаемым архивом (запись «{displayName}»).");
        switch (format)
        {
            case NestedArchiveFormat.Zip:
                return ListZip(stream);
            case NestedArchiveFormat.Tar:
                return ListTar(stream);
            case NestedArchiveFormat.SevenZip:
            case NestedArchiveFormat.Rar:
                return ListSharpCompress(stream);
            default: // Gzip/BZip2/Xz/Zstd — однофайловые; состав — tar внутри сжатия
                var decompressed = Decompress(stream, format);
                if (LooksLikeTar(decompressed))
                {
                    decompressed.Position = 0;
                    return ListTar(decompressed);
                }

                return SingleFileEntries(decompressed, displayName);
        }
    }

    /// <summary>
    /// Открывает запись вложенного архива в потоке; возвращает автономный
    /// поток-копию (вне жизненного цикла исходного потока).
    /// </summary>
    public static Stream OpenEntry(Stream stream, string entryName)
    {
        var format = DetectFormat(stream) ?? throw new InvalidDataException("Поток не является архивом.");
        switch (format)
        {
            case NestedArchiveFormat.Zip:
                return OpenZipEntry(stream, entryName);
            case NestedArchiveFormat.Tar:
                return OpenTarEntry(stream, entryName);
            case NestedArchiveFormat.SevenZip:
            case NestedArchiveFormat.Rar:
                return OpenSharpCompressEntry(stream, entryName);
            default:
                return Decompress(stream, format);
        }
    }

    private static IReadOnlyList<ArchiveEntry> ListZip(Stream stream)
    {
        var result = new List<ArchiveEntry>();
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in archive.Entries)
        {
            var isDir = entry.FullName.EndsWith('/');
            var name = entry.FullName.TrimEnd('/');
            result.Add(new ArchiveEntry(
                name,
                isDir,
                entry.Length,
                entry.CompressedLength,
                entry.LastWriteTime != default
                    ? entry.LastWriteTime
                    : DateTimeOffset.UnixEpoch));
        }

        return result;
    }

    private static Stream OpenZipEntry(Stream stream, string entryName)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var target = archive.GetEntry(entryName)
            ?? throw new FileNotFoundException($"Запись «{entryName}» не найдена в архиве.");
        var buffer = new MemoryStream();
        using (var source = target.Open())
        {
            source.CopyTo(buffer);
        }

        buffer.Position = 0;
        return buffer;
    }

    /// <summary>Листинг tar из потока (последовательное чтение заголовков).</summary>
    private static IReadOnlyList<ArchiveEntry> ListTar(Stream stream)
    {
        var result = new List<ArchiveEntry>();
        while (true)
        {
            var header = ReadExactly(stream, 512);
            if (header is null) break;
            if (header.All(b => b == 0)) break; // конец архива

            var name = ReadName(header.AsSpan(0, 100));
            if (name.Length == 0) continue;
            var isDir = header[156] == (byte)'5';
            var size = ReadOctal(header.AsSpan(124, 12));
            var mtime = ReadOctal(header.AsSpan(136, 12));
            result.Add(new ArchiveEntry(
                name,
                isDir,
                size,
                size,
                new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(mtime)));

            // пропускаем данные записи с выравниванием до 512
            var payload = size + ((512 - size % 512) % 512);
            var skip = new byte[512];
            var remaining = payload;
            while (remaining > 0)
            {
                var n = stream.Read(skip, 0, (int)Math.Min(skip.Length, remaining));
                if (n <= 0) break;
                remaining -= n;
            }
        }

        return result;
    }

    private static Stream OpenTarEntry(Stream stream, string entryName)
    {
        while (true)
        {
            var header = ReadExactly(stream, 512);
            if (header is null) break;
            if (header.All(b => b == 0)) break;

            var name = ReadName(header.AsSpan(0, 100));
            var isDir = header[156] == (byte)'5';
            var size = ReadOctal(header.AsSpan(124, 12));
            var payload = size + ((512 - size % 512) % 512);

            var data = ReadExactly(stream, (int)payload) ?? new byte[0];
            if (name == entryName && !isDir)
            {
                return new MemoryStream(data, 0, (int)size, writable: false);
            }

            // если запись короче блока — остальные байты уже прочитаны вместе с padding
        }

        throw new FileNotFoundException($"Запись «{entryName}» не найдена в tar-архиве.");
    }

    private static IReadOnlyList<ArchiveEntry> ListSharpCompress(Stream stream)
    {
        var result = new List<ArchiveEntry>();
        using var archive = ArchiveFactory.OpenArchive(stream, null);
        foreach (var entry in archive.Entries)
        {
            if (entry is not SharpCompress.Common.IEntry info || info.IsDirectory) continue;
            result.Add(new ArchiveEntry(
                (info.Key ?? string.Empty).Replace('\\', '/'),
                false,
                info.Size,
                info.CompressedSize,
                info.LastModifiedTime is { } modified
                    ? new DateTimeOffset(DateTime.SpecifyKind(modified, DateTimeKind.Utc))
                    : DateTimeOffset.UnixEpoch));
        }

        return result;
    }

    private static Stream OpenSharpCompressEntry(Stream stream, string entryName)
    {
        using var archive = ArchiveFactory.OpenArchive(stream, null);
        foreach (var entry in archive.Entries)
        {
            if (entry is not SharpCompress.Common.IEntry info || info.IsDirectory) continue;
            if (info.Key?.Replace('\\', '/') != entryName) continue;
            var buffer = new MemoryStream();
            entry.WriteTo(buffer); // IArchiveEntry: данные записи в память
            buffer.Position = 0;
            return buffer;
        }

        throw new FileNotFoundException($"Запись «{entryName}» не найдена в архиве.");
    }

    /// <summary>Распаковывает однофайловый формат в память.</summary>
    private static MemoryStream Decompress(Stream stream, NestedArchiveFormat format)
    {
        Stream decompressor = format switch
        {
            NestedArchiveFormat.Gzip => new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true),
            NestedArchiveFormat.BZip2 => SharpCompress.Compressors.BZip2.BZip2Stream.Create(
                stream, SharpCompressionMode.Decompress, decompressConcatenated: false),
            NestedArchiveFormat.Xz => new SharpCompress.Compressors.Xz.XZStream(stream),
            NestedArchiveFormat.Zstd => new ZstandardStream(stream, CompressionMode.Decompress, leaveOpen: true),
            _ => throw new InvalidDataException($"Формат {format} не является однофайловым."),
        };

        using (decompressor)
        {
            var buffer = new MemoryStream();
            decompressor.CopyTo(buffer);
            buffer.Position = 0;
            return buffer;
        }
    }

    /// <summary>Записи однофайлового формата: имя — из displayName без известной сигнатуры.</summary>
    private static IReadOnlyList<ArchiveEntry> SingleFileEntries(MemoryStream decompressed, string displayName)
    {
        var name = displayName;
        foreach (var extension in new[] { ".tar.gz", ".tgz", ".tar.bz2", ".tar.xz", ".gz", ".bz2", ".xz", ".zst" })
        {
            if (name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^extension.Length];
                break;
            }
        }

        if (name.Length == 0) name = displayName;
        return
        [
            new ArchiveEntry(
                name,
                false,
                decompressed.Length,
                decompressed.Length,
                default),
        ];
    }

    private static bool LooksLikeTar(MemoryStream decompressed)
    {
        if (decompressed.Length < 262) return false;
        var head = new byte[262];
        decompressed.Position = 0;
        _ = decompressed.Read(head);
        return head.AsSpan(257, 5).SequenceEqual(UstarMagic);
    }

    private static byte[]? ReadExactly(Stream stream, int count)
    {
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = stream.Read(buffer.AsSpan(read));
            if (n <= 0) break;
            read += n;
        }

        return read == count ? buffer : null;
    }

    private static string ReadName(ReadOnlySpan<byte> field)
    {
        var end = field.IndexOf((byte)0);
        if (end < 0) end = field.Length;
        return System.Text.Encoding.UTF8.GetString(field[..end]).TrimEnd('\0');
    }

    private static long ReadOctal(ReadOnlySpan<byte> field)
    {
        var value = 0L;
        foreach (var b in field)
        {
            if (b < (byte)'0' || b > (byte)'7') break;
            value = (value << 3) | (b - (byte)'0');
        }

        return value;
    }
}