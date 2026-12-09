using System.Diagnostics;

namespace FiFM.Core;

/// <summary>
/// Результат выполнения команды командной строки (CMD-01):
/// строки вывода, код возврата и новый текущий каталог (для cd).
/// </summary>
public sealed record CommandResult
{
    /// <summary>Строки вывода команды.</summary>
    public IReadOnlyList<string> Output { get; init; } = [];

    /// <summary>Код возврата внешней команды (0 — успех; встроенные: 0/1).</summary>
    public int ExitCode { get; init; }

    /// <summary>Новый текущий каталог (только для cd); null — каталог не менялся.</summary>
    public string? NewDirectory { get; init; }

    /// <summary>Каталог был изменён командой cd.</summary>
    public bool DirectoryChanged => NewDirectory is not null;

    /// <summary>Вывод как одна строка (для отображения).</summary>
    public string Text => string.Join(Environment.NewLine, Output);
}

/// <summary>
/// Командная строка FiFM (CMD-01): встроенные команды cd/pwd/echo/dir и
/// запуск внешних программ через оболочку ОС (cmd.exe /c в Windows,
/// /bin/sh -c в Unix) в текущем каталоге панели с захватом вывода.
/// </summary>
public sealed class CommandShell
{
    private readonly List<string> _history = [];

    /// <summary>История введённых команд (новые в конце).</summary>
    public IReadOnlyList<string> History => _history;

    /// <summary>
    /// Выполняет строку команды в указанном рабочем каталоге.
    /// Встроенные: cd, pwd, echo, dir (alias ls). Остальное — внешняя команда.
    /// </summary>
    public CommandResult Execute(string line, string workingDir, IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(fs);

        var trimmed = line.Trim();
        if (trimmed.Length == 0) return new CommandResult();

        _history.Add(trimmed);

        var tokens = Tokenize(trimmed);
        return tokens[0].ToLowerInvariant() switch
        {
            "cd" => Cd(tokens, workingDir, fs),
            "pwd" => new CommandResult { Output = [workingDir] },
            "echo" => new CommandResult { Output = [string.Join(' ', tokens.Skip(1))] },
            "dir" or "ls" => Dir(fs, workingDir),
            _ => ExecuteExternal(trimmed, workingDir),
        };
    }

    /// <summary>cd: разрешает путь относительно текущего каталога; ошибки — в выводе.</summary>
    private static CommandResult Cd(IReadOnlyList<string> tokens, string workingDir, IFileSystem fs)
    {
        if (tokens.Count < 2)
            return new CommandResult { Output = ["Использование: cd <путь>"], ExitCode = 1 };

        var target = Resolve(workingDir, tokens[1], fs.SupportsPosixPaths);
        if (!fs.Exists(target))
            return new CommandResult { Output = [$"Каталог не найден: {target}"], ExitCode = 1 };
        if (!fs.IsDirectory(target))
            return new CommandResult { Output = [$"Это не каталог: {target}"], ExitCode = 1 };

        return new CommandResult { NewDirectory = target };
    }

    /// <summary>dir/ls: список элементов каталога (имя, размер, дата).</summary>
    private static CommandResult Dir(IFileSystem fs, string workingDir)
    {
        try
        {
            var entries = fs.ListDirectory(workingDir, new DirectoryListOptions(false, null));
            var lines = new List<string>(entries.Count);
            foreach (var e in entries)
            {
                var kind = e.IsDirectory ? "<DIR>" : $"{e.Size,12:N0}";
                lines.Add($"{e.Modified:yyyy-MM-dd HH:mm}  {kind}  {e.Name}");
            }
            return new CommandResult { Output = lines };
        }
        catch (Exception ex)
        {
            return new CommandResult { Output = [$"Ошибка: {ex.Message}"], ExitCode = 1 };
        }
    }

    /// <summary>
    /// Запуск внешней команды через оболочку ОС с захватом вывода.
    /// Публичный метод — пользовательские команды палитры (CMD-03) выполняются
    /// как внешние, без разбора встроенных команд.
    /// </summary>
    public static CommandResult ExecuteExternal(string line, string workingDir)
    {
        var isWin = OperatingSystem.IsWindows();
        var psi = new ProcessStartInfo
        {
            FileName = isWin ? "cmd.exe" : "/bin/sh",
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(isWin ? "/c" : "-c");
        psi.ArgumentList.Add(line);

        try
        {
            using var process = Process.Start(psi)!;
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();

            var output = new List<string>();
            output.AddRange(SplitLines(stdout));
            output.AddRange(SplitLines(stderr));
            return new CommandResult { Output = output, ExitCode = process.ExitCode };
        }
        catch (Exception ex)
        {
            return new CommandResult { Output = [$"Ошибка запуска: {ex.Message}"], ExitCode = 1 };
        }
    }

    /// <summary>
    /// Разрешает путь относительно workingDir: абсолютные пути (и «/» для POSIX,
    /// «C:\» для Windows) — как есть; остальное объединяется с текущим каталогом;
    /// «..» поднимается на уровень выше, «.» — остаётся.
    /// </summary>
    public static string Resolve(string workingDir, string path, bool posix)
    {
        if (string.IsNullOrWhiteSpace(path)) return workingDir;

        bool absolute = posix
            ? path.StartsWith('/', StringComparison.Ordinal)
            : path.StartsWith('/') || path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':';

        var combined = absolute ? path : System.IO.Path.Combine(workingDir, path);

        // Выделяем диск Windows в корень, чтобы не путать его с сегментами пути
        var root = string.Empty;
        if (!posix && combined.Length >= 3 && char.IsLetter(combined[0]) && combined[1] == ':')
        {
            root = combined[0] + ":\\";
            combined = combined.Substring(2);
        }

        // Нормализация «..» и «.»:split по обоим типам разделителей,
        // сборка — разделителем целевой платформы
        var parts = combined.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var stack = new List<string>();
        foreach (var part in parts)
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                continue;
            }
            stack.Add(part);
        }

        var separator = posix ? '/' : '\\';
        if (posix) return separator + string.Join(separator, stack);
        return root + string.Join(separator, stack);
    }

    /// <summary>Разбивает строку команды на токены с учётом кавычек.</summary>
    public static IReadOnlyList<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        var quoteChar = '\0';

        foreach (var c in line)
        {
            if (inQuotes)
            {
                if (c == quoteChar) inQuotes = false;
                else current.Append(c);
            }
            else if (c is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0) { tokens.Add(current.ToString()); current.Clear(); }
            }
            else
            {
                current.Append(c);
            }
        }
        if (current.Length > 0) tokens.Add(current.ToString());
        return tokens;
    }

    private static IEnumerable<string> SplitLines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
}