namespace FiFM.Core;

/// <summary>Запись о диске: путь корня, метка и свободное место.</summary>
public sealed record DriveItem(string Path, string Label, long FreeSpace)
{
    /// <summary>Короткое отображение: «G: (метка)» или «/».</summary>
    public string Display => Label.Length > 0 ? $"{Path} ({Label})" : Path;
}

/// <summary>Поставщик списка дисков (абстракция для тестируемости).</summary>
public interface IDriveProvider
{
    /// <summary>Возвращает доступные (готовые) диски/точки монтирования.</summary>
    IReadOnlyList<DriveItem> GetDrives();
}

/// <summary>
/// Реальный поставщик дисков: кроссплатформенно через <see cref="DriveInfo"/>.
/// На Windows вернёт готовые логические диски, на Unix — корень «/».
/// </summary>
public sealed class RealDriveProvider : IDriveProvider
{
    /// <inheritdoc />
    public IReadOnlyList<DriveItem> GetDrives()
    {
        var list = new List<DriveItem>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady) continue; // несмонтированные/пустые приводы пропускаем
                list.Add(new DriveItem(
                    drive.RootDirectory.FullName,
                    drive.VolumeLabel ?? string.Empty,
                    drive.AvailableFreeSpace));
            }
            catch (IOException) { /* привод недоступен — пропускаем */ }
            catch (UnauthorizedAccessException) { /* нет доступа — пропускаем */ }
            catch (ArgumentException) { /* некорректный путь — пропускаем */ }
        }
        return list;
    }
}

/// <summary>Сервис дисков: отдаёт список дисков для панели и горячих клавиш.</summary>
public sealed class DriveService
{
    private readonly IDriveProvider _provider;

    public DriveService(IDriveProvider provider) => _provider = provider;

    /// <summary>Список доступных дисков.</summary>
    public IReadOnlyList<DriveItem> GetDrives() => _provider.GetDrives();

    /// <summary>
    /// Индекс диска, на котором находится путь; -1 если диск не найден.
    /// Сравнивается корень пути с корнем диска.
    /// </summary>
    public static int FindDriveIndex(string path, IReadOnlyList<DriveItem> drives)
    {
        try
        {
            var root = TrimSeparators(Path.GetPathRoot(Path.GetFullPath(path)) ?? string.Empty);
            for (var i = 0; i < drives.Count; i++)
                if (string.Equals(TrimSeparators(drives[i].Path), root, PathComparison()))
                    return i;
        }
        catch (ArgumentException) { /* некорректный путь */ }
        return -1;
    }

    /// <summary>
    /// Следующий диск относительно текущего пути: шаг +1 (вперёд) или -1 (назад),
    /// с переходом через конец списка. Если дисков нет или путь не найден — null.
    /// </summary>
    public static string? NextDrive(string path, IReadOnlyList<DriveItem> drives, int step)
    {
        if (drives.Count == 0) return null;
        var index = FindDriveIndex(path, drives);
        var next = index < 0 ? 0 : (index + step + drives.Count * 2) % drives.Count;
        return drives[next].Path;
    }

    private static StringComparison PathComparison() =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Убирает конечные разделители для сравнения путей.</summary>
    private static string TrimSeparators(string path) =>
        path.TrimEnd(Path.DirectorySeparatorChar, '/', '\\');
}
