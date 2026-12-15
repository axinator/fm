using System.Text;
using System.Text.RegularExpressions;

namespace FiFM.Core;

/// <summary>Уровень важности записи лога.</summary>
public enum LogLevel
{
    /// <summary>Отладка.</summary>
    Debug = 0,
    /// <summary>Информация.</summary>
    Info = 1,
    /// <summary>Предупреждение.</summary>
    Warning = 2,
    /// <summary>Ошибка.</summary>
    Error = 3,
}

/// <summary>Безопасное логирование (SEC-05): маскировка секретов (пароли,
/// токены, ключи) в сообщениях перед записью, уровень-фильтр, кольцевой
/// in-memory буфер и опциональный файловый sink. Логи не должны содержать
/// учётные данные подключения — все совпадения с паттернами секретов
/// заменяются на «***».</summary>
public sealed partial class SafeLogger : IDisposable
{
    /// <summary>Паттерны чувствительных параметров: password=…, token=…, key=…, secret=…, Authorization: …</summary>
    private static readonly Regex SecretPattern = new(
        @"\b(password|passwd|pwd|token|secret|api[_-]?key|access[_-]?key|session[_-]?key|auth)\b(\s*[:=]\s*)(\S+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Паттерн заголовка Authorization (Basic/Bearer …).</summary>
    private static readonly Regex AuthHeaderPattern = new(
        @"\b(Authorization)\b(\s*:\s*)([A-Za-z0-9\-._~+/]+=*(\s+[A-Za-z0-9\-._~+/]+=*)?)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Паттерн URL с учётными данными в userinfo: scheme://user:pass@host.</summary>
    private static readonly Regex UrlCredentialsPattern = new(
        @"://([^:/@\s]+):([^@\s]+)@",
        RegexOptions.Compiled);

    private readonly object _gate = new();
    private readonly List<LogRecord> _records = new();
    private readonly int _capacity;
    private StreamWriter? _file;
    private LogLevel _minLevel;
    private readonly object _levelGate = new();

    /// <summary>Создаёт логгер с кольцевым буфером и минимальным уровнем.</summary>
    /// <param name="minLevel">Минимальный уровень записи (по умолчанию Info).</param>
    /// <param name="capacity">Ёмкость кольцевого буфера (по умолчанию 1000).</param>
    public SafeLogger(LogLevel minLevel = LogLevel.Info, int capacity = 1000)
    {
        _minLevel = minLevel;
        _capacity = capacity > 0 ? capacity : throw new ArgumentOutOfRangeException(nameof(capacity));
    }

    /// <summary>Минимальный уровень записи.</summary>
    public LogLevel MinLevel
    {
        get { lock (_levelGate) return _minLevel; }
        set { lock (_levelGate) _minLevel = value; }
    }

    /// <summary>Открыть файловый sink (дописывать в файл).</summary>
    public void OpenFile(string path, bool append = true)
    {
        lock (_gate)
        {
            _file?.Dispose();
            _file = new StreamWriter(path, append, Encoding.UTF8) { AutoFlush = true };
        }
    }

    /// <summary>Записать сообщение уровня Debug.</summary>
    public void Debug(string message) => Write(LogLevel.Debug, message);

    /// <summary>Записать сообщение уровня Info.</summary>
    public void Info(string message, string? category = null) => Write(LogLevel.Info, message, category);

    /// <summary>Записать сообщение уровня Warning.</summary>
    public void Warning(string message) => Write(LogLevel.Warning, message);

    /// <summary>Записать сообщение уровня Error.</summary>
    public void Error(string message, string? category = null) => Write(LogLevel.Error, message, category);

    /// <summary>Записать сообщение с уровнем и категории.</summary>
    public void Write(LogLevel level, string message, string? category = null)
    {
        if (level < MinLevel) return;
        var safe = Redact(message ?? string.Empty);
        var record = new LogRecord(DateTime.Now, level, category, safe);

        lock (_gate)
        {
            if (_records.Count >= _capacity) _records.RemoveAt(0);
            _records.Add(record);
            _file?.WriteLine(record.ToString());
        }
    }

    /// <summary>Снимок записей (от старых к новым).</summary>
    public IReadOnlyList<LogRecord> Records
    {
        get { lock (_gate) return _records.ToList(); }
    }

    /// <summary>Маскировка секретов в произвольном тексте (публичный API для тестов и переиспользования).</summary>
    /// <param name="text">Исходный текст.</param>
    /// <returns>Текст с заменёнными секретами.</returns>
    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // scheme://user:pass@host → scheme://user:***@host
        var result = UrlCredentialsPattern.Replace(text, m => $"://{m.Groups[1].Value}:***@");
        // Authorization: Basic/Base64… → Authorization: ***
        result = AuthHeaderPattern.Replace(result, m => $"{m.Groups[1].Value}{m.Groups[2].Value}***");
        // password=secret / "password": "x" → ***
        result = SecretPattern.Replace(result, m => $"{m.Groups[1].Value}{m.Groups[2].Value}***");
        return result;
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        lock (_gate)
        {
            _file?.Dispose();
            _file = null;
        }
        GC.SuppressFinalize(this);
    }
}

/// <summary>Запись лога.</summary>
/// <param name="Timestamp">Время записи.</param>
/// <param name="Level">Уровень.</param>
/// <param name="Category">Категория (опционально).</param>
/// <param name="Message">Сообщение (уже замаскированное).</param>
public readonly record struct LogRecord(DateTime Timestamp, LogLevel Level, string? Category, string Message)
{
    /// <summary>Человекочитаемое представление.</summary>
    public override string ToString() =>
        $"{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level}]{(Category is null ? "" : $" [{Category}]")} {Message}";
}