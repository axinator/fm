using Avalonia;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Точка входа приложения FiFM (двухпанельный файловый менеджер).
/// Поддерживает CLI-аргументы и единственный экземпляр (CMD-08):
/// вторичный запуск передаёт пути работающему экземпляру и завершается.
/// </summary>
internal static class Program
{
    /// <summary>Запуск Avalonia-приложения.</summary>
    public static void Main(string[] args)
    {
        var options = CliOptions.Parse(args);
        if (options.Help)
        {
            PrintUsage();
            return;
        }
        if (options.Version)
        {
            Console.WriteLine($"FiFM {GetVersion()}");
            return;
        }

        // Единственный экземпляр (CMD-08): вторичный передаёт аргументы основному
        var gate = new SingleInstanceGate();
        if (!gate.IsPrimary)
        {
            gate.TrySendArguments(args);
            return;
        }

        App.CliGate = gate;

        // Отчёты о сбоях (OS-06): необработанные исключения сохраняются в каталог crash-reports
        CrashReporter.Install(AppContext.BaseDirectory, GetVersion());

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            gate.Dispose();
        }
    }

    /// <summary>Выводит справку по аргументам командной строки.</summary>
    private static void PrintUsage() => Console.WriteLine(
        """
        FiFM — двухпанельный файловый менеджер.
        Использование: FiFM [ключи] [путь ...]
          путь ...     открыть каталог в панели (первый — активная панель,
                       второй — вторая панель)
          --help, -?   эта справка
          --version    показать версию
        """);

    /// <summary>Версия сборки приложения.</summary>
    private static string GetVersion() =>
        typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "1.0";

    /// <summary>Конфигурация Avalonia (ширина, тайминги, платформа).</summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}