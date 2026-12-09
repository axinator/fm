using System.Diagnostics;

namespace FiFM.Core;

/// <summary>
/// Запуск приложений и открытие файлов системными средствами.
/// Отделён от остального ядра, чтобы тесты могли подменять <see cref="ProcessStarter"/>.
/// </summary>
public interface IProcessStarter
{
    /// <summary>Запускает процесс с аргументами в рабочем каталоге.</summary>
    void Start(string fileName, string? arguments, string workingDirectory);
}

/// <summary>Реальный запуск процессов (kLauncher для Windows, open/xdg для Linux).</summary>
public sealed class SystemProcessStarter : IProcessStarter
{
    /// <inheritdoc />
    public void Start(string fileName, string? arguments, string workingDirectory)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            WorkingDirectory = workingDirectory,
            UseShellExecute = true, // открывает файл через ассоциацию ОС
        };
        if (arguments is not null) psi.Arguments = arguments;
        Process.Start(psi);
    }
}

/// <summary>
/// Сервис открытия файлов и вызова системных действий.
/// </summary>
public sealed class LauncherService
{
    private readonly IProcessStarter _starter;

    public LauncherService(IProcessStarter starter) => _starter = starter;

    /// <summary>Открыть файл в приложении по умолчанию (двойной щелчок на файле).</summary>
    public void OpenFile(string fullPath)
    {
        // Windows: cmd start / Linux: xdg-open / macOS: open
        if (OperatingSystem.IsWindows())
            _starter.Start("cmd", $"/c start \"\" \"{fullPath}\"", Path.GetDirectoryName(fullPath)!);
        else if (OperatingSystem.IsLinux())
            _starter.Start("xdg-open", $"\"{fullPath}\"", Path.GetDirectoryName(fullPath)!);
        else
            _starter.Start("open", fullPath, Path.GetDirectoryName(fullPath)!);
    }

    /// <summary>
    /// Открыть терминал (субшелл, CMD-02) в указанном каталоге:
    /// в Windows сначала пробуется Windows Terminal, при его отсутствии — cmd.
    /// </summary>
    public void OpenTerminal(string directory)
    {
        if (OperatingSystem.IsWindows())
        {
            // Windows Terminal — современный терминал по умолчанию (CMD-02)
            try
            {
                _starter.Start("wt", $"-d \"{directory}\"", directory);
                return;
            }
            catch (Exception)
            {
                // wt не установлен — запускаем классический cmd
            }
            _starter.Start("cmd", null, directory);
        }
        else
            // Пробуем несколько популярных терминалов по порядку
            foreach (var term in new[] { "x-terminal-emulator", "gnome-terminal", "konsole", "xterm" })
            {
                try
                {
                    _starter.Start(term, null, directory);
                    return;
                }
                catch (Exception)
                {
                    // Терминал не найден — пробуем следующий
                }
            }
    }
}
