using Avalonia;

namespace FiFM.App;

/// <summary>
/// Точка входа приложения FiFM (двухпанельный файловый менеджер).
/// </summary>
internal static class Program
{
    /// <summary>Запуск Avalonia-приложения.</summary>
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    /// <summary>Конфигурация Avalonia (ширина, тайминги, платформа).</summary>
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
