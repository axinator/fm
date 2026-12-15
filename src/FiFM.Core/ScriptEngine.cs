namespace FiFM.Core;

/// <summary>
/// Результат выполнения скрипта (CMD-05): успешность, построчный вывод
/// и номер строки первой ошибки (0, если ошибок не было).
/// </summary>
public sealed record ScriptResult(
    bool Succeeded,
    IReadOnlyList<string> Output,
    int ErrorLine)
{
    /// <summary>Вывод как единый текст.</summary>
    public string Text => string.Join(Environment.NewLine, Output);
}

/// <summary>
/// Скриптовый движок FiFM (CMD-05): выполняет построчный скрипт с
/// встроенными командами над <see cref="IFileSystem"/>:
/// <c>echo</c>, <c>cd</c>, <c>pwd</c>, <c>mkdir</c>, <c>touch</c>,
/// <c>rm</c>, <c>rmdir</c>, <c>copy</c>, <c>move</c>, <c>rename</c>,
/// <c>list</c>, <c>set ИМЯ=значение</c> и подстановка <c>%ИМЯ%</c>.
/// Строки начинающиеся с <c>#</c> — комментарии; пустые строки пропускаются.
/// Ошибка прерывает выполнение и сообщает номер строки.
/// </summary>
public sealed class ScriptEngine
{
    private readonly IFileSystem _fs;
    private readonly Dictionary<string, string> _vars = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Создаёт движок для указанной файловой системы.</summary>
    public ScriptEngine(IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(fs);
        _fs = fs;
    }

    /// <summary>Переменные, заданные командой <c>set</c>.</summary>
    public IReadOnlyDictionary<string, string> Variables => _vars;

    /// <summary>
    /// Выполняет скрипт из каталога <paramref name="startDir"/>.
    /// </summary>
    public ScriptResult Run(string script, string startDir)
    {
        ArgumentNullException.ThrowIfNull(script);
        var output = new List<string>();
        var dir = startDir;

        var lines = script.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = ExpandVars(lines[i].Trim());
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var error = ExecuteLine(line, ref dir, output);
            if (error is not null)
                return new ScriptResult(false, [.. output, $"Ошибка (строка {i + 1}): {error}"], i + 1);
        }

        return new ScriptResult(true, output, 0);
    }

    /// <summary>Выполняет одну строку; возвращает текст ошибки или null.</summary>
    private string? ExecuteLine(string line, ref string dir, List<string> output)
    {
        var parts = CommandShell.Tokenize(line);
        if (parts.Count == 0) return null;
        var command = parts[0].ToLowerInvariant();
        var args = parts.Skip(1).ToArray();

        switch (command)
        {
            case "echo":
                output.Add(line["echo".Length..].Trim());
                return null;

            case "cd":
                if (args.Length != 1) return "cd: нужен один аргумент";
                var target = Path.IsPathRooted(args[0]) ? args[0] : Path.Combine(dir, args[0]);
                if (!_fs.IsDirectory(target)) return $"cd: каталог не найден: {args[0]}";
                dir = target;
                return null;

            case "pwd":
                output.Add(dir);
                return null;

            case "mkdir":
                if (args.Length != 1) return "mkdir: нужен один аргумент";
                _fs.CreateDirectory(Resolve(dir, args[0]));
                return null;

            case "touch":
                if (args.Length != 1) return "touch: нужен один аргумент";
                _fs.CreateFile(Resolve(dir, args[0]));
                return null;

            case "rm":
                if (args.Length != 1) return "rm: нужен один аргумент";
                var rmPath = Resolve(dir, args[0]);
                if (!_fs.Exists(rmPath)) return $"rm: файл не найден: {args[0]}";
                _fs.DeleteFile(rmPath);
                return null;

            case "rmdir":
                if (args.Length != 1) return "rmdir: нужен один аргумент";
                var rdPath = Resolve(dir, args[0]);
                if (!_fs.IsDirectory(rdPath)) return $"rmdir: каталог не найден: {args[0]}";
                _fs.DeleteDirectory(rdPath);
                return null;

            case "copy":
                if (args.Length != 2) return "copy: нужно два аргумента";
                var copySrc = Resolve(dir, args[0]);
                var copyDst = Resolve(dir, args[1]);
                if (!_fs.Exists(copySrc)) return $"copy: источник не найден: {args[0]}";
                if (_fs.IsDirectory(copySrc)) _fs.CopyDirectory(copySrc, copyDst, overwrite: true);
                else _fs.CopyFile(copySrc, copyDst, overwrite: true);
                return null;

            case "move":
                if (args.Length != 2) return "move: нужно два аргумента";
                var moveSrc = Resolve(dir, args[0]);
                var moveDst = Resolve(dir, args[1]);
                if (!_fs.Exists(moveSrc)) return $"move: источник не найден: {args[0]}";
                _fs.Move(moveSrc, moveDst, overwrite: true);
                return null;

            case "rename":
                if (args.Length != 2) return "rename: нужно два аргумента";
                var renSrc = Resolve(dir, args[0]);
                var renDst = Path.Combine(dir, args[1]);
                if (!_fs.Exists(renSrc)) return $"rename: источник не найден: {args[0]}";
                _fs.Move(renSrc, renDst, overwrite: false);
                return null;

            case "list":
                foreach (var entry in _fs.ListDirectory(dir, new DirectoryListOptions(ShowHidden: false)))
                    output.Add($"{(entry.IsDirectory ? "<DIR>" : "     ")} {entry.Name}");
                return null;

            case "set":
                var assignment = string.Join(' ', args);
                var eq = assignment.IndexOf('=');
                if (eq <= 0) return "set: формат ИМЯ=значение";
                _vars[assignment[..eq].Trim()] = assignment[(eq + 1)..].Trim();
                return null;

            default:
                return $"неизвестная команда: {command}";
        }
    }

    private static string Resolve(string dir, string path)
        => Path.IsPathRooted(path) ? path : Path.Combine(dir, path);

    /// <summary>Подставляет %ИМЯ% из переменных; неизвестные остаются.</summary>
    private string ExpandVars(string line)
    {
        var result = new System.Text.StringBuilder(line.Length);
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '%' && i + 1 < line.Length)
            {
                var end = line.IndexOf('%', i + 1);
                if (end > i + 1)
                {
                    var name = line[(i + 1)..end];
                    if (_vars.TryGetValue(name, out var value))
                    {
                        result.Append(value);
                        i = end;
                        continue;
                    }
                }
            }
            result.Append(line[i]);
        }
        return result.ToString();
    }
}