using Avalonia;
using Avalonia.Styling;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Применение темы оформления (светлая / тёмная / системная).
/// Управляет RequestedThemeVariant приложения — FluentTheme
/// автоматически переключает палитру ресурсов.
/// </summary>
public static class ThemeHelper
{
    /// <summary>Применяет тему ко всему приложению.</summary>
    /// <param name="theme">Режим темы из конфигурации.</param>
    public static void Apply(AppTheme theme)
    {
        if (Application.Current is null) return;

        Application.Current.RequestedThemeVariant = theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            // Default — следовать системной теме ОС (светлая/тёмная)
            _ => ThemeVariant.Default,
        };
    }
}
