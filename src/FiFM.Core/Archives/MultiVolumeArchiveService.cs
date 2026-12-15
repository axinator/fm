using System.Text.Json;

namespace FiFM.Core.Archives;

/// <summary>
///ARC-05: Многотомные (разбиенные на части) ZIP-архивы.
///Архив создаётся целиком (ArchiveCreator), затем режется на тома фиксированного
///размера (SplitJoinService) с манифестом <c>.fmvol.json</c> (имя, размер тома,
///число томов, SHA-256 исходного архива). Извлечение: склейка томов во
///временный ZIP → проверка хеша → распаковка через ArchiveService.
/// </summary>
public sealed class MultiVolumeArchiveService
{
    /// <summary>Имя файла манифеста многотомного архива (добавляется к имени .zip).</summary>
    public const string ManifestSuffix = ".fmvol.json";

    /// <summary>Префикс имён томов (к нему SplitJoinService добавляет _000, _001, ...).</summary>
    public const string VolumePrefix = "part";

    private readonly SplitJoinService _splitter;
    private readonly ArchiveService _archives;

    /// <summary>Создать сервис.</summary>
    public MultiVolumeArchiveService(SplitJoinService splitter, ArchiveService? archives = null)
    {
        _splitter = splitter ?? throw new ArgumentNullException(nameof(splitter));
        _archives = archives ?? new ArchiveService();
    }

    /// <summary>Создать многотомный архив из перечисленных путей.</summary>
    /// <param name="archivePath">Базовый путь архива (.zip); тома и манифест кладутся рядом.</param>
    /// <param name="sourcePaths">Упаковываемые файлы/каталоги.</param>
    /// <param name="volumeSize">Максимальный размер тома в байтах.</param>
    /// <param name="overwrite">Перезаписывать существующие тома/манифест.</param>
    /// <param name="progress">Прогресс склейки томов (байты).</param>
    /// <returns>Путь к манифесту созданного архива.</returns>
    /// <exception cref="FileNotFoundException">Источник не найден.</exception>
    /// <exception cref="IOException">Архив уже существует без overwrite.</exception>
    public string Create(string archivePath, IReadOnlyList<string> sourcePaths,
        long volumeSize = SplitJoinService.DefaultChunkSize, bool overwrite = false,
        IProgress<TransferProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (volumeSize <= 0) throw new ArgumentOutOfRangeException(nameof(volumeSize), "Размер тома должен быть положительным");

        var dir = GetDirectory(archivePath);
        var manifestPath = ManifestPath(archivePath);
        if (!overwrite && File.Exists(manifestPath))
            throw new IOException($"Многотомный архив уже существует: {manifestPath}");

        // 1. Собираем полный ZIP во временный файл
        var tempZip = archivePath + ".tmp.zip";
        try
        {
            if (File.Exists(tempZip)) File.Delete(tempZip);
            ArchiveCreator.CreateZip(tempZip, sourcePaths, overwrite: true);

            // 2. Режем на тома
            var split = _splitter.Split(tempZip, dir, volumeSize, prefix: VolumePrefix, progress: progress);
            if (!split.Succeeded)
                throw new IOException(string.Join("; ", split.Errors));

            // 3. Пишем манифест
            var manifest = new MultiVolumeManifest(
                Path.GetFileName(archivePath),
                volumeSize,
                split.PartsCreated,
                split.SourceHash,
                DateTimeOffset.Now);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest));
            return manifestPath;
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* не критично */ }
        }
    }

    /// <summary>Распаковать многотомный архив (по манифесту) в каталог назначения.</summary>
    /// <param name="archivePath">Базовый путь архива (.zip) или путь к манифесту.</param>
    /// <param name="destinationDir">Каталог распаковки.</param>
    /// <param name="overwrite">Перезаписывать существующие файлы.</param>
    /// <param name="progress">Прогресс склейки томов (байты).</param>
    /// <returns>Число распакованных записей.</returns>
    /// <exception cref="FileNotFoundException">Манифест или том не найден.</exception>
    /// <exception cref="InvalidDataException">Хеш склеенного архива не совпал.</exception>
    public int Extract(string archivePath, string destinationDir, bool overwrite = false,
        IProgress<TransferProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(archivePath);
        ArgumentException.ThrowIfNullOrEmpty(destinationDir);

        var manifest = ReadManifest(archivePath);
        var dir = GetDirectory(archivePath);
        var volumes = new List<string>(manifest.VolumeCount);
        for (int i = 0; i < manifest.VolumeCount; i++)
        {
            var volume = Path.Combine(dir, $"{VolumePrefix}_{i:D3}");
            if (!File.Exists(volume))
                throw new FileNotFoundException($"Том не найден: {volume}");
            volumes.Add(volume);
        }

        var tempZip = Path.Combine(Path.GetTempPath(), "fifm-mva-" + Guid.NewGuid().ToString("N")[..8] + ".zip");
        try
        {
            // Склейка с проверкой хеша
            var join = _splitter.Join(volumes, tempZip, expectedHash: manifest.SourceHash,
                overwrite: true, progress: progress);
            if (!join.Succeeded)
                throw new InvalidDataException(string.Join("; ", join.Errors));

            if (!Directory.Exists(destinationDir)) Directory.CreateDirectory(destinationDir);
            return _archives.ExtractAll(tempZip, destinationDir, overwrite);
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* не критично */ }
        }
    }

    /// <summary>Список томов архива (по манифесту), в правильном порядке.</summary>
    public IReadOnlyList<string> ListVolumes(string archivePath)
    {
        var manifest = ReadManifest(archivePath);
        var dir = GetDirectory(archivePath);
        var volumes = new List<string>(manifest.VolumeCount);
        for (int i = 0; i < manifest.VolumeCount; i++)
            volumes.Add(Path.Combine(dir, $"{VolumePrefix}_{i:D3}"));
        return volumes;
    }

    /// <summary>Путь манифеста для базового пути архива.</summary>
    public static string ManifestPath(string archivePath)
    {
        // Если передан путь к манифесту — возвращаем как есть
        if (archivePath.EndsWith(ManifestSuffix, StringComparison.OrdinalIgnoreCase))
            return archivePath;
        return Path.ChangeExtension(archivePath, null) + ManifestSuffix;
    }

    private static MultiVolumeManifest ReadManifest(string archivePath)
    {
        var manifestPath = ManifestPath(archivePath);
        if (!File.Exists(manifestPath))
            throw new FileNotFoundException($"Манифест многотомного архива не найден: {manifestPath}");
        var manifest = JsonSerializer.Deserialize<MultiVolumeManifest>(File.ReadAllText(manifestPath))
            ?? throw new InvalidDataException("Некорректный манифест многотомного архива");
        if (manifest.VolumeCount <= 0)
            throw new InvalidDataException("Манифест: число томов должно быть положительным");
        return manifest;
    }

    private static string GetDirectory(string path) =>
        Path.GetDirectoryName(Path.GetFullPath(path)) ??
        throw new ArgumentException($"Не удалось определить каталог: {path}");

    private sealed record MultiVolumeManifest(
        string ArchiveName,
        long VolumeSize,
        int VolumeCount,
        string? SourceHash,
        DateTimeOffset Created);
}