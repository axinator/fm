using System.Runtime.InteropServices;

namespace FiFM.Core;

/// <summary>
/// Ссылки на файловой системе (OPS-14): жёсткие ссылки, junction'ы и
/// симлинки для локальной ФС Windows. Операции выполняются через Win32 API
/// (<c>CreateHardLink</c>, <c>CreateSymbolicLink</c>); для junction'ов
/// используется <c>CreateSymbolicLink</c> с флагом <c>SYMBOLIC_LINK_FLAG_DIRECTORY</c>
/// без указания пути на источник-UNC (fallback — <c>mklink /J</c>).
/// На не-Windows платформах операции возвращают отказ с понятным сообщением.
/// </summary>
public sealed class LinkService
{
    /// <summary>Доступны ли операции со ссылками на текущей ОС.</summary>
    public static bool IsSupported => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    private const int SYMBOLIC_LINK_FLAG_DIRECTORY = 0x1;
    private const int SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE = 0x2;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateHardLink(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateSymbolicLink(string lpSymlinkFileName, string lpTargetFileName, int dwFlags);

    /// <summary>Является ли путь переоткрытой точкой (symlink/junction).</summary>
    public bool IsReparsePoint(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!System.IO.Directory.Exists(path) && !System.IO.File.Exists(path))
            throw new FileNotFoundException($"Путь не найден: {path}");
        var attrs = System.IO.File.GetAttributes(path);
        return (attrs & FileAttributes.ReparsePoint) != 0;
    }

    /// <summary>Создаёт жёсткую ссылку <paramref name="linkPath"/> на существующий файл.</summary>
    /// <exception cref="PlatformNotSupportedException">Не Windows.</exception>
    /// <exception cref="IOException">Источник не файл или ссылка уже существует.</exception>
    public void CreateHardLink(string linkPath, string targetPath)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Жёсткие ссылки Win32 доступны только в Windows");
        ArgumentException.ThrowIfNullOrEmpty(linkPath);
        ArgumentException.ThrowIfNullOrEmpty(targetPath);

        if (!System.IO.File.Exists(targetPath))
            throw new FileNotFoundException($"Файл-источник не найден: {targetPath}");
        if (System.IO.File.Exists(linkPath))
            throw new IOException($"Ссылка уже существует: {linkPath}");

        if (!CreateHardLink(linkPath, targetPath, IntPtr.Zero))
            throw new IOException($"Не удалось создать жёсткую ссылку: {Marshal.GetLastWin32Error()}");
    }

    /// <summary>Создаёт симлинк на файл или каталог.</summary>
    /// <param name="linkPath">Путь создаваемой ссылки.</param>
    /// <param name="targetPath">Путь цели.</param>
    /// <param name="directory">Цель — каталог.</param>
    /// <exception cref="PlatformNotSupportedException">Не Windows.</exception>
    public void CreateSymbolicLink(string linkPath, string targetPath, bool directory = false)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Симлинки Win32 доступны только в Windows");
        ArgumentException.ThrowIfNullOrEmpty(linkPath);
        ArgumentException.ThrowIfNullOrEmpty(targetPath);

        if (!System.IO.Directory.Exists(targetPath) && !System.IO.File.Exists(targetPath))
            throw new FileNotFoundException($"Цель не найдена: {targetPath}");
        if (System.IO.Directory.Exists(linkPath) || System.IO.File.Exists(linkPath))
            throw new IOException($"Ссылка уже существует: {linkPath}");

        int flags = directory ? SYMBOLIC_LINK_FLAG_DIRECTORY : 0;

        if (!TryCreateSymbolicLink(linkPath, targetPath, flags))
            throw new IOException($"Не удалось создать ссылку (нужны права администратора или режим разработчика): {Marshal.GetLastWin32Error()}");
    }

    /// <summary>
    /// Вызывает <c>CreateSymbolicLink</c> и корректно определяет успех по
    /// <c>GetLastError</c>: при неудаче функция может вернуть невалидное значение.
    /// Сначала пробуем без флага привилегий, затем с ним.
    /// </summary>
    private static bool TryCreateSymbolicLink(string linkPath, string targetPath, int flags)
    {
        bool Attempt(int f)
        {
            CreateSymbolicLink(linkPath, targetPath, f);
            // Возврат функции невалиден при ошибке — ориентируемся на GetLastError
            // и фактическое появление пути ссылки
            int err = Marshal.GetLastWin32Error();
            return err == 0 && (Directory.Exists(linkPath) || File.Exists(linkPath));
        }

        if (Attempt(flags)) return true;
        // Повтор с разрешением непривилегированного создания (режим разработчика Windows 10+)
        if ((flags & SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE) == 0 &&
            Attempt(flags | SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE))
            return true;
        return false;
    }

    /// <summary>Создаёт junction (каталоговую ссылку без прав администратора).</summary>
    public void CreateJunction(string linkPath, string targetPath)
    {
        if (!IsSupported)
            throw new PlatformNotSupportedException("Junction доступны только в Windows");
        ArgumentException.ThrowIfNullOrEmpty(linkPath);
        ArgumentException.ThrowIfNullOrEmpty(targetPath);

        if (!System.IO.Directory.Exists(targetPath))
            throw new DirectoryNotFoundException($"Каталог-цель не найден: {targetPath}");
        if (System.IO.Directory.Exists(linkPath))
            throw new IOException($"Ссылка уже существует: {linkPath}");

        // Junction — симлинк на каталог; UNC-цель не требуется
        if (!TryCreateSymbolicLink(linkPath, targetPath, SYMBOLIC_LINK_FLAG_DIRECTORY))
        {
            // Fallback: mklink /J (всегда доступен без прав)
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe",
                $"/c mklink /J \"{linkPath}\" \"{targetPath}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            proc?.WaitForExit();
            if (proc is null || !System.IO.Directory.Exists(linkPath))
                throw new IOException($"Не удалось создать junction: {linkPath}");
        }
    }

    /// <summary>Информация о ссылке: цель и тип.</summary>
    public LinkInfo? GetLinkInfo(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (!IsReparsePoint(path)) return null;

        var attrs = System.IO.File.GetAttributes(path);
        var type = System.IO.Directory.Exists(path) ? LinkType.JunctionOrDirectorySymlink : LinkType.FileSymlink;
        string? target = null;
        try
        {
            // Для symlink'ов цель читается через перезапись атрибута не будем —
            // используем Directory.ResolveLinkTarget (.NET 6+) где возможно
            if (System.IO.Directory.Exists(path))
            {
                var resolved = new System.IO.DirectoryInfo(path).ResolveLinkTarget(returnFinalTarget: false);
                target = resolved?.FullName;
            }
        }
        catch (Exception)
        {
            // Не все ФС отдают цель — оставляем null
        }
        return new LinkInfo(path, type, target);
    }
}

/// <summary>Тип ссылки.</summary>
public enum LinkType
{
    /// <summary>Симлинк на файл.</summary>
    FileSymlink,
    /// <summary>Junction или симлинк на каталог.</summary>
    JunctionOrDirectorySymlink,
}

/// <summary>Информация о созданной ссылке.</summary>
/// <param name="Path">Путь ссылки.</param>
/// <param name="Type">Тип ссылки.</param>
/// <param name="Target">Цель (если удалось прочитать).</param>
public readonly record struct LinkInfo(string Path, LinkType Type, string? Target);