using System.IO.Compression;

namespace FiFM.Core.Archives;

/// <summary>
/// ARC-03: поставщик для Zstandard-файлов (`.zst`) — однофайловое сжатие,
/// стиль *.gz. Реализован на встроенном <see cref="ZstandardStream"/> BCL
/// (.NET 9+), без внешних зависимостей.
/// </summary>
public sealed class ZstandardArchiveProvider : IArchiveProvider
{
    /// <inheritdoc/>
    public string Format => "zst";

    /// <inheritdoc/>
    public bool CanOpen(string archiveFile) =>
        System.IO.Path.GetExtension(archiveFile).Equals(".zst", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public IReadOnlyList<ArchiveEntry> List(string archiveFile)
    {
        var info = new System.IO.FileInfo(archiveFile);
        // Имя распакованного файла: убираем окончание .zst
        var name = info.Name.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)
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
        new ZstandardStream(
            System.IO.File.OpenRead(archiveFile),
            CompressionMode.Decompress,
            leaveOpen: false);

    /// <inheritdoc/>
    public int Extract(string archiveFile, string entryName, string destinationDir, bool overwrite)
    {
        var info = new System.IO.FileInfo(archiveFile);
        var name = info.Name.EndsWith(".zst", StringComparison.OrdinalIgnoreCase)
            ? info.Name[..^4]
            : info.Name;
        var target = System.IO.Path.Combine(destinationDir, name);
        if (System.IO.File.Exists(target) && !overwrite) return 0;
        System.IO.Directory.CreateDirectory(destinationDir);
        using var input = System.IO.File.OpenRead(archiveFile);
        using var zstd = new ZstandardStream(input, CompressionMode.Decompress);
        using var output = System.IO.File.Create(target);
        zstd.CopyTo(output);
        return 1;
    }
}