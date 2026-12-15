using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Xunit;

namespace FiFM.App.Tests;

/// <summary>
/// QA-01 «UI-тесты на Avalonia.Headless»: проверка создания главного окна
/// и базовой структуры UI в headless-режиме.
/// </summary>
public class MainWindowHeadlessTests
{
    // Настройка Avalonia возможна только один раз за процесс — кэшируем приложение
    private static readonly Lazy<Application> AppInstance = new(() =>
    {
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions())
            .SetupWithoutStarting();
        return Application.Current!;
    });

    [AvaloniaFact]
    public void MainWindow_Creates_WithTitle()
    {
        var _ = AppInstance.Value;
        var window = new FiFM.App.MainWindow();
        try
        {
            Assert.NotNull(window.Content);
            // Заголовок окна — «FiFM — …» (UI-08)
            Assert.Contains("FiFM", window.Title ?? string.Empty);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MainWindow_DataContext_IsViewModel()
    {
        var _ = AppInstance.Value;
        var window = new FiFM.App.MainWindow();
        try
        {
            Assert.IsType<MainViewModel>(window.DataContext);
            var vm = (MainViewModel)window.DataContext;
            Assert.NotNull(vm.Active);
        }
        finally
        {
            window.Close();
        }
    }
}
