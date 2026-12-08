namespace FiFM.Core.Trash;

using System.Runtime.InteropServices;

/// <summary>
/// Корзина Linux/Unix по спецификации freedesktop.org (OPS-04):
/// файлы переносятся в ~/.local/share/Trash/files, метаданные —
/// в ~/.local/share/Trash/info с исходным путём.
/// </summary>
public sealed class LinuxTrashBackend : ITrashBackend
{
    public bool IsSupported =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ||
        RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    public void SendToTrash(string path)
    {
        if (!IsSupported) throw new NotSupportedException("Корзина freedesktop доступна только на Linux/macOS");

        var trashDir = Path.Combine(Home(), ".local", "share", "Trash");
        var filesDir = Path.Combine(trashDir, "files");
        var infoDir = Path.Combine(trashDir, "info");
        Directory.CreateDirectory(filesDir);
        Directory.CreateDirectory(infoDir);

        var name = UniqueName(filesDir, Path.GetFileName(path));
        var target = Path.Combine(filesDir, name);

        if (Directory.Exists(path)) Directory.Move(path, target);
        else File.Move(path, target);

        // Файл метаданных: исходный путь и время удаления
        var info = $"[Trash Info]\nPath={path}\nDeletionDate={DateTime.Now:yyyy-MM-dd'T'HH:mm:ss}\n";
        File.WriteAllText(Path.Combine(infoDir, name + ".trashinfo"), info);
    }

    private static string UniqueName(string dir, string name)
    {
        if (!File.Exists(Path.Combine(dir, name)) && !Directory.Exists(Path.Combine(dir, name)))
            return name;
        // Конфликт имён: добавляем счётчик (как делает Nautilus)
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (int i = 1; i < 1000; i++)
        {
            var candidate = $"{stem}.{i}{ext}";
            if (!File.Exists(Path.Combine(dir, candidate)) && !Directory.Exists(Path.Combine(dir, candidate)))
                return candidate;
        }
        return name;
    }

    private static string Home() =>
        Environment.GetEnvironmentVariable("HOME") ??
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
}