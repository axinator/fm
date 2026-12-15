namespace FiFM.Core;

/// <summary>
/// Отчёты о сбоях (OS-06): захват необработанных исключений и
/// сохранение отчёта в файл. Проверка обновлений — через
/// <see cref="UpdateChecker"/>.
/// </summary>
public static class CrashReporter
{
    /// <summary>Каталог отчётов о сбоях (рядом с каталогом приложения).</summary>
    public static string ReportDirectory(string exeDirectory) =>
        Path.Combine(exeDirectory, "crash-reports");

    /// <summary>Имя файла отчёта по времени сбоя.</summary>
    public static string ReportFileName(DateTime timestamp) =>
        "crash-" + timestamp.ToString("yyyyMMdd-HHmmss") + ".log";

    /// <summary>
    /// Формирует текст отчёта о сбое.
    /// </summary>
    /// <param name="exception">Необработанное исключение.</param>
    /// <param name="version">Версия приложения.</param>
    /// <param name="timestamp">Время сбоя.</param>
    public static string BuildReport(Exception exception, string version, DateTime timestamp)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return string.Join('\n', new[]
        {
            "Отчёт о сбое FiFM",
            $"Время: {timestamp:yyyy-MM-dd HH:mm:ss}",
            $"Версия: {version}",
            $"Исключение: {exception.GetType().FullName}",
            $"Сообщение: {exception.Message}",
            string.Empty,
            "Стек вызовов:",
            exception.ToString(),
        });
    }

    /// <summary>
    /// Сохраняет отчёт о сбое в каталог отчётов. Возвращает путь к файлу
    /// или null, если сохранение не удалось (сбой не должен ронять приложение).
    /// </summary>
    public static string? Save(string exeDirectory, Exception exception, string version, DateTime? timestamp = null)
    {
        try
        {
            var dir = ReportDirectory(exeDirectory);
            Directory.CreateDirectory(dir);
            var ts = timestamp ?? DateTime.Now;
            var path = Path.Combine(dir, ReportFileName(ts));
            File.WriteAllText(path, BuildReport(exception, version, ts));
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Подключает глобальный обработчик необработанных исключений.</summary>
    public static void Install(string exeDirectory, string version)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Save(exeDirectory, e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "неизвестная ошибка"), version);
    }
}

/// <summary>Результат проверки обновлений.</summary>
/// <param name="UpdateAvailable">Есть ли новая версия.</param>
/// <param name="LatestVersion">Последняя известная версия.</param>
/// <param name="DownloadUrl">Ссылка на загрузку.</param>
/// <param name="Error">Ошибка проверки (null — если проверка прошла успешно).</param>
public record UpdateCheckResult(bool UpdateAvailable, string? LatestVersion, string? DownloadUrl, string? Error = null)
{
    /// <summary>Успешная проверка без обновлений.</summary>
    public static UpdateCheckResult UpToDate(string current) =>
        new(false, current, null);

    /// <summary>Ошибка проверки.</summary>
    public static UpdateCheckResult Failed(string error) =>
        new(false, null, null, error);
}

/// <summary>
/// Проверка обновлений (OS-06): сравнение версий и извлечение
/// информации из JSON-манифеста. Сетевая загрузка вынесена в
/// колбэк — ядро не зависит от конкретного транспорта.
/// </summary>
public static class UpdateChecker
{
    /// <summary>
    /// Сравнивает две версии вида «1.2.3». Возвращает положительное число,
    /// если a новее b; отрицательное — если старее; 0 — равны.
    /// </summary>
    public static int CompareVersions(string a, string b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var pa = ParseVersion(a);
        var pb = ParseVersion(b);
        for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var va = i < pa.Length ? pa[i] : 0;
            var vb = i < pb.Length ? pb[i] : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    private static int[] ParseVersion(string version)
    {
        var core = version.Trim();
        if (core.StartsWith('v') || core.StartsWith('V')) core = core[1..];
        // Отбрасываем суффиксы вида «1.2.3-beta»
        var dash = core.IndexOfAny(['-', '+']);
        if (dash >= 0) core = core[..dash];
        var parts = core.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var result = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], out result[i]))
                result[i] = 0;
        return result;
    }

    /// <summary>
    /// Проверяет обновления по манифесту.
    /// </summary>
    /// <param name="currentVersion">Текущая версия приложения.</param>
    /// <param name="manifestJson">JSON-манифест: {"version":"...","url":"..."}.</param>
    public static UpdateCheckResult Check(string currentVersion, string manifestJson)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(manifestJson);
            var root = doc.RootElement;
            if (!root.TryGetProperty("version", out var versionEl))
                return UpdateCheckResult.Failed("манифест не содержит version");
            var latest = versionEl.GetString();
            if (string.IsNullOrEmpty(latest))
                return UpdateCheckResult.Failed("пустой version в манифесте");
            string? url = null;
            if (root.TryGetProperty("url", out var urlEl)) url = urlEl.GetString();
            return CompareVersions(latest, currentVersion) > 0
                ? new UpdateCheckResult(true, latest, url)
                : UpdateCheckResult.UpToDate(currentVersion);
        }
        catch (System.Text.Json.JsonException ex)
        {
            return UpdateCheckResult.Failed(ex.Message);
        }
    }
}
