using System.Text;

namespace FiFM.Core.Archives;

/// <summary>
/// Поставщик для TAR-архивов (.tar; распаковка gzip — через <see cref="GzipArchiveProvider"/>
/// либо автоматически для .tar.gz по расширению).
/// Реализует собственный чтение заголовков ustar (512-байтные блоки).
/// </summary>
public sealed class TarArchiveProvider : IArchiveProvider
{
    /// <summary>Размер заголовка записи TAR.</summary>
    private const int HeaderSize = 512;

    /// <summary>Максимальный размер TAR-архива без явного ограничения.</summary>
    private const long MaxSize = long.MaxValue;

    /// <inheritdoc/>
    public string Format => "tar";

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile)
    {
        var name = System.IO.Path.GetFileName(archiveFile).ToLowerInvariant();
        return name.EndsWith(".tar", StringComparison.Ordinal)
            || name.EndsWith(".tar.gz", StringComparison.Ordinal)
            || name.EndsWith(".tgz", StringComparison.Ordinal);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        var result = new List<ArchiveEntry>();
        foreach (var (header, payloadStart) in ReadHeaders(archiveFile))
        {
            var name = ReadString(header, 0, 100);
            if (name.Length == 0) continue;
            var isDir = header[156] == (byte)'5';
            var size = ReadOctal(header, 124, 12);
            var mtime = ReadOctal(header, 136, 12);
            result.Add(new ArchiveEntry(
                name,
                isDir,
                size,
                size,
                DateTimeOffset.FromUnixTimeSeconds(mtime)));
        }
        return result;
    }

    /// <inheritdoc/>
    public Stream OpenEntry(string archiveFile, string entryName)
    {
        foreach (var (header, payloadStart) in ReadHeaders(archiveFile))
        {
            var name = ReadString(header, 0, 100);
            if (!name.Equals(entryName, StringComparison.OrdinalIgnoreCase)) continue;
            if (header[156] == (byte)'5')
                throw new InvalidOperationException($"«{entryName}» — каталог, а не файл.");
            var size = ReadOctal(header, 124, 12);
            // Копия блока полезной нагрузки в память (архивы обычно небольшие)
            using var input = OpenPayload(archiveFile);
            input.Seek(payloadStart, SeekOrigin.Begin);
            var buffer = new byte[size];
            input.ReadExactly(buffer);
            return new MemoryStream(buffer, writable: false);
        }
        throw new FileNotFoundException($"Запись не найдена: {entryName}", entryName);
    }

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        var count = 0;
        System.IO.Directory.CreateDirectory(destinationDir);
        foreach (var (header, payloadStart) in ReadHeaders(archiveFile))
        {
            var name = ReadString(header, 0, 100).TrimEnd('/');
            if (name.Length == 0) continue;
            if (!Matches(name, entryName)) continue;

            var target = System.IO.Path.Combine(destinationDir, name);
            if (header[156] == (byte)'5')
            {
                System.IO.Directory.CreateDirectory(target);
                continue;
            }
            if (System.IO.File.Exists(target) && !overwrite) continue;

            var size = ReadOctal(header, 124, 12);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            using var input = OpenPayload(archiveFile);
            input.Seek(payloadStart, SeekOrigin.Begin);
            using var output = System.IO.File.Create(target);
            var remaining = size;
            var buffer = new byte[81920];
            while (remaining > 0)
            {
                var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
                if (read <= 0) break;
                output.Write(buffer, 0, read);
                remaining -= read;
            }
            count++;
        }
        return count;
    }

    /// <summary>Сопоставление имени записи с запрошенным именем.</summary>
    private static bool Matches(string name, string entryName)
    {
        var a = name.Replace('\\', '/');
        var b = entryName.Replace('\\', '/');
        return a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Открывает поток с учётом gzip-обёртки (.tar.gz, .tgz).</summary>
    private static Stream OpenPayload(string archiveFile)
    {
        var name = System.IO.Path.GetFileName(archiveFile).ToLowerInvariant();
        Stream input = System.IO.File.OpenRead(archiveFile);
        if (name.EndsWith(".gz", StringComparison.Ordinal))
        {
            // GZipStream не поддерживает Seek — буферизуем распакованные данные
            var decompressed = new System.IO.Compression.GZipStream(input, System.IO.Compression.CompressionMode.Decompress);
            var buffer = new MemoryStream();
            decompressed.CopyTo(buffer);
            buffer.Position = 0;
            decompressed.Dispose();
            return buffer;
        }
        return input;
    }

    /// <summary>Перебирает заголовки записей TAR; для каждой отдаёт заголовок и позицию данных.</summary>
    private static IEnumerable<(byte[] Header, long PayloadStart)> ReadHeaders(string archiveFile)
    {
        using var input = OpenPayload(archiveFile);
        var header = new byte[HeaderSize];
        while (true)
        {
            var read = input.Read(header);
            if (read < HeaderSize) yield break; // конец архива или полный нулевой блок
            if (header.All(b => b == 0)) yield break; // два нулевых блока — конец
            var payloadStart = input.Position;
            yield return (header, payloadStart);
            // Пропускаем полезную нагрузку, выровненную по 512 байт.
            // Читаем и отбрасываем явно — это гарантирует продвижение даже
            // при повреждённых полях размера (защита от бесконечного цикла).
            var size = ReadOctal(header, 124, 12);
            var padded = (size + HeaderSize - 1) / HeaderSize * HeaderSize;
            var skip = new byte[8192];
            while (padded > 0)
            {
                var toRead = (int)Math.Min(skip.Length, padded);
                var got = input.Read(skip, 0, toRead);
                if (got <= 0) break; // конец архива
                padded -= got;
            }
        }
    }

    /// <summary>Читает ASCII-строку из поля заголовка.</summary>
    private static string ReadString(byte[] buffer, int offset, int length)
    {
        var slice = buffer.AsSpan(offset, length);
        var end = slice.IndexOf((byte)0);
        if (end >= 0) slice = slice[..end];
        return Encoding.UTF8.GetString(slice);
    }

    /// <summary>Читает число в восьмеричном формате из поля заголовка TAR.</summary>
    private static long ReadOctal(byte[] buffer, int offset, int length)
    {
        var text = ReadString(buffer, offset, length).Trim();
        long value = 0;
        foreach (var ch in text)
        {
            if (ch < '0' || ch > '7') break; // пробелы/нулевое завершение — конец числа
            value = value * 8 + (ch - '0');
        }
        return value;
    }
}