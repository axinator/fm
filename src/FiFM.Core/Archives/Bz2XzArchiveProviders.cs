using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.Xz;
using SharpCompressionMode = SharpCompress.Compressors.CompressionMode;

namespace FiFM.Core.Archives;

/// <summary>
/// ARC-03: поставщик для BZip2-файлов (`.bz2`) — однофайловое сжатие,
/// стиль *.gz. Реализован на <see cref="BZip2Stream"/> SharpCompress.
/// </summary>
public sealed class BZip2ArchiveProvider : IArchiveProvider
{
    /// <inheritdoc/>
    public string Format => "bz2";

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile)
    {
        var name = System.IO.Path.GetFileName(archiveFile);
        // Составное .tar.bz2 — это tar-архив, его обслуживает отдельный поставщик
        return System.IO.Path.GetExtension(archiveFile).Equals(".bz2", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith(".tar.bz2", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        var info = new System.IO.FileInfo(archiveFile);
        // Имя распакованного файла: убираем окончание .bz2
        var name = info.Name.EndsWith(".bz2", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^4]
            : info.Name;
        return
        [
            new ArchiveEntry(
                name,
                false,
                info.Length, // точный размер неизвестен без распаковки
                info.Length,
                new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)),
        ];
    }

    /// <inheritdoc/>
    public Stream OpenEntry(string archiveFile, string entryName) =>
        BZip2Stream.Create(
            System.IO.File.OpenRead(archiveFile),
            SharpCompressionMode.Decompress,
            decompressConcatenated: false);

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        var info = new System.IO.FileInfo(archiveFile);
        var name = info.Name.EndsWith(".bz2", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^4]
            : info.Name;
        var target = System.IO.Path.Combine(destinationDir, name);
        if (System.IO.File.Exists(target) && !overwrite) return 0;
        System.IO.Directory.CreateDirectory(destinationDir);
        using var input = System.IO.File.OpenRead(archiveFile);
        using var bz2 = BZip2Stream.Create(input, SharpCompressionMode.Decompress, decompressConcatenated: false);
        using var output = System.IO.File.Create(target);
        bz2.CopyTo(output);
        return 1;
    }
}

/// <summary>
/// ARC-03: поставщик для XZ-файлов (`.xz`) — однофайловое сжатие,
/// стиль *.gz. Реализован на <see cref="XZStream"/> SharpCompress.
/// </summary>
public sealed class XzArchiveProvider : IArchiveProvider
{
    /// <inheritdoc/>
    public string Format => "xz";

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile)
    {
        var name = System.IO.Path.GetFileName(archiveFile);
        // Составное .tar.xz — это tar-архив, его обслуживает отдельный поставщик
        return System.IO.Path.GetExtension(archiveFile).Equals(".xz", StringComparison.OrdinalIgnoreCase)
            && !name.EndsWith(".tar.xz", StringComparison.OrdinalIgnoreCase);
    }

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        var info = new System.IO.FileInfo(archiveFile);
        // Имя распакованного файла: убираем окончание .xz
        var name = info.Name.EndsWith(".xz", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^3]
            : info.Name;
        return
        [
            new ArchiveEntry(
                name,
                false,
                info.Length, // точный размер неизвестен без распаковки
                info.Length,
                new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero)),
        ];
    }

    /// <inheritdoc/>
    public Stream OpenEntry(string archiveFile, string entryName) =>
        new XZStream(System.IO.File.OpenRead(archiveFile));

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        var info = new System.IO.FileInfo(archiveFile);
        var name = info.Name.EndsWith(".xz", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^3]
            : info.Name;
        var target = System.IO.Path.Combine(destinationDir, name);
        if (System.IO.File.Exists(target) && !overwrite) return 0;
        System.IO.Directory.CreateDirectory(destinationDir);
        using var input = System.IO.File.OpenRead(archiveFile);
        using var xz = new XZStream(input);
        using var output = System.IO.File.Create(target);
        xz.CopyTo(output);
        return 1;
    }
}