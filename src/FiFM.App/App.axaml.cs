using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Класс приложения Avalonia: загружает XAML-ресурсы и создаёт главное окно.
/// </summary>
public class App : Application
{
    /// <summary>
    /// Шлюз единственного экземпляра (CMD-08); устанавливается Program
    /// в основном экземпляре; аргументы вторичного запуска открывают каталоги.
    /// </summary>
    public static SingleInstanceGate? CliGate { get; set; }

    /// <inheritdoc />
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;

            // Пути из вторичного запуска (CMD-08) открываются в панелях
            if (CliGate is { } gate)
                gate.ArgumentsReceived += arguments => window.OpenPathsFromCli(arguments);
        }
        base.OnFrameworkInitializationCompleted();
    }
}