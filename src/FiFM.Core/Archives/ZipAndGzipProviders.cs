using System.IO.Compression;

namespace FiFM.Core.Archives;

/// <summary>
/// Поставщик для ZIP-архивов (System.IO.Compression).
/// Каталоги внутри архива represented как записи с именем, оканчивающимся на '/'.
/// </summary>
public sealed class ZipArchiveProvider : IArchiveProvider
{
    /// <summary>
    /// Лимиты защиты от zip-bomb при извлечении (ARC-07).
    /// По умолчанию — <see cref="ArchiveLimits.Max"/>; для доверенных
    /// сценариев можно задать <see cref="ArchiveLimits.Unlimited"/>.
    /// </summary>
    public ArchiveLimits Limits { get; set; } = ArchiveLimits.Max;

    /// <summary>
    /// ARC-08: кодировка имён записей без флага UTF-8 (legacy-ZIP из DOS/Windows).
    /// По умолчанию UTF-8 — .NET сам определяет флаг; свойство позволяет явно
    /// задать CP866/CP1251 для архивов, созданных старыми утилитами.
    /// </summary>
    public System.Text.Encoding? EntryNameEncoding { get; set; }

    /// <inheritdoc/>
    public string Format => ArchivePath.ZipScheme;

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile) =>
        System.IO.Path.GetExtension(archiveFile).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        using var zip = OpenZip(archiveFile);
        var result = new List<ArchiveEntry>();
        foreach (var entry in zip.Entries)
        {
            bool isDir = entry.FullName.EndsWith('/');
            result.Add(new ArchiveEntry(
                entry.FullName,
                isDir,
                entry.Length,
                entry.CompressedLength,
                entry.LastWriteTime != default
                    ? entry.LastWriteTime
                    : DateTimeOffset.UnixEpoch));
        }
        return result;
    }

    /// <inheritdoc/>
    public Stream OpenEntry(string archiveFile, string entryName)
    {
        var zip = OpenZip(archiveFile);
        try
        {
            var entry = zip.GetEntry(entryName)
                ?? throw new FileNotFoundException($"Запись не найдена: {entryName}", entryName);
            if (entry.Length == 0 && entry.FullName.EndsWith('/'))
                throw new InvalidOperationException($"«{entryName}» — каталог, а не файл.");
            // обёртка: при dispose записи освобождается и сам архив (дескрипторы файла)
            return new EntryStream(zip, entry.Open());
        }
        catch
        {
            zip.Dispose();
            throw;
        }
    }

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        var count = 0;
        using var zip = OpenZip(archiveFile);
        foreach (var entry in zip.Entries)
        {
            if (!MatchesEntry(entry.FullName, entryName)) continue;

            // ARC-07: защита от zip-slip — запись не должна выходить из целевого каталога
            if (!ArchiveSafety.IsSafeEntryName(entry.FullName) ||
                !ArchiveSafety.IsUnderDestination(destinationDir, entry.FullName))
                throw new InvalidDataException(
                    $"Небезопасная запись архива (защита от zip-slip): «{entry.FullName}».");

            if (entry.FullName.EndsWith('/'))
            {
                // Извлечение каталога — создаём структуру каталогов
                System.IO.Directory.CreateDirectory(
                    System.IO.Path.Combine(destinationDir, entry.FullName));
                continue;
            }

            // ARC-07: защита от zip-bomb — проверяем размеры до распаковки
            if (ArchiveSafety.CheckBomb(entry.Length, entry.CompressedLength, Limits) is string bombReason)
                throw new InvalidDataException(
                    $"Запись «{entry.FullName}» заблокирована (защита от zip-bomb): {bombReason}");

            var target = System.IO.Path.Combine(destinationDir, entry.FullName);
            if (System.IO.File.Exists(target) && !overwrite) continue;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite);
            count++;
        }
        return count;
    }

    /// <summary>Сопоставляет запись архива с запрошенным именем (учитывает вложенные пути).</summary>
    private static bool MatchesEntry(string fullName, string entryName)
    {
        var a = fullName.TrimEnd('/').Replace('\\', '/');
        var b = entryName.TrimEnd('/').Replace('\\', '/');
        return a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Открывает ZIP-архив для чтения.</summary>
    private ZipArchive OpenZip(string archiveFile) =>
        new(System.IO.File.OpenRead(archiveFile), ZipArchiveMode.Read, leaveOpen: false, EntryNameEncoding);

    /// <summary>
    /// VFS-06: поток записи ZIP, который при dispose освобождает и открытый
    /// архив (ранее дескрипторы файла оставались до сборки мусора).
    /// </summary>
    private sealed class EntryStream : Stream
    {
        private readonly ZipArchive _zip;
        private readonly Stream _entry;

        public EntryStream(ZipArchive zip, Stream entry)
        {
            _zip = zip;
            _entry = entry;
        }

        public override bool CanRead => _entry.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => _entry.Length;
        public override long Position
        {
            get => _entry.Position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _entry.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => _entry.Read(buffer);
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _entry.Dispose();
                _zip.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>
/// Поставщик для gzip-файлов (однофайловое сжатие, стиль *.gz / *.tgz).
/// Содержит ровно один «файл» — распакованное содержимое.
/// </summary>
public sealed class GzipArchiveProvider : IArchiveProvider
{
    /// <inheritdoc/>
    public string Format => ArchivePath.GzScheme;

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile) =>
        System.IO.Path.GetExtension(archiveFile).Equals(".gz", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        var info = new System.IO.FileInfo(archiveFile);
        // Имя распакованного файла: убираем окончание .gz
        var name = info.Name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^3]
            : info.Name;
        return
        [
            new ArchiveEntry(
                name,
                false,
                // Точный размер неизвестен без распаковки — указываем размер архива
                info.Length,
                info.Length,
                new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)),
        ];
    }

    /// <inheritdoc/>
    public Stream OpenEntry(string archiveFile, string entryName) =>
        new GZipStream(
            System.IO.File.OpenRead(archiveFile),
            CompressionMode.Decompress,
            leaveOpen: false);

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        var info = new System.IO.FileInfo(archiveFile);
        var name = info.Name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^3]
            : info.Name;
        var target = System.IO.Path.Combine(destinationDir, name);
        if (System.IO.File.Exists(target) && !overwrite) return 0;
        System.IO.Directory.CreateDirectory(destinationDir);
        using var input = System.IO.File.OpenRead(archiveFile);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = System.IO.File.Create(target);
        gzip.CopyTo(output);
        return 1;
    }
}