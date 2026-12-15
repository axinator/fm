namespace FiFM.Core;

/// <summary>Результат выполнения shell-команды (открыть в проводнике и т. п.).</summary>
public sealed record ShellCommandResult(bool Succeeded, string Command, IReadOnlyList<string> Errors)
{
    public static ShellCommandResult Ok(string command) => new(true, command, []);
    public static ShellCommandResult Fail(string command, string error) => new(false, command, [error]);
}

/// <summary>
/// Команды оболочки для «показать в проводнике» (OS-04):
/// на Windows — explorer /select (выделяет файл), на других ОС —
/// открывает каталог штатными средствами (xdg-open/open).
/// </summary>
public sealed class ShowInExplorerService
{
    private readonly IProcessStarter _starter;

    public ShowInExplorerService(IProcessStarter starter)
    {
        ArgumentNullException.ThrowIfNull(starter);
        _starter = starter;
    }

    /// <summary>Формирует строку команды для отладки/тестов (без запуска).</summary>
    public string BuildCommand(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (OperatingSystem.IsWindows())
            return $"explorer /select,{path}";
        return OperatingSystem.IsMacOS()
            ? $"open -R \"{path}\""
            : $"xdg-open \"{Path.GetDirectoryName(path) ?? path}\"";
    }

    /// <summary>
    /// Показывает элемент в файловом менеджере ОС. Для каталога
    /// открывается сам каталог. Ошибки запуска возвращаются в результате.
    /// </summary>
    public ShellCommandResult Show(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);

        if (OperatingSystem.IsWindows() && !Directory.Exists(path) && !File.Exists(path))
            return ShellCommandResult.Fail(BuildCommand(path), $"Элемент не найден: {path}");

        var command = OperatingSystem.IsWindows() && Directory.Exists(path)
            ? $"explorer \"{path}\""
            : BuildCommand(path);
        try
        {
            _starter.Start(
                OperatingSystem.IsWindows() ? "explorer" : "xdg-open",
                OperatingSystem.IsWindows() ? (Directory.Exists(path) ? path : $"/select,{path}") : command,
                Environment.CurrentDirectory);
            return ShellCommandResult.Ok(command);
        }
        catch (Exception ex)
        {
            return ShellCommandResult.Fail(command, ex.Message);
        }
    }
}
