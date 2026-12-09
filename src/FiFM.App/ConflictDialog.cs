using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог конфликтов имён (OPS-03, стиль TC): при копировании/перемещении
/// в целевом каталоге уже есть одноимённые элементы. Выбор правила:
/// перезаписать / пропустить / переименовать; опция «применить ко всем».
/// </summary>
public sealed class ConflictDialog : Window
{
    /// <summary>Выбор пользователя: правило + «применить ко всем».</summary>
    /// <param name="Rule">Выбранное правило.</param>
    /// <param name="ApplyToAll">Запомнить правило до конца сеанса.</param>
    public readonly record struct Choice(ConflictRule Rule, bool ApplyToAll);

    /// <summary>Показывает диалог модально; null — отмена.</summary>
    public static async Task<Choice?> Show(IReadOnlyList<string> conflictNames)
    {
        var owner = (Avalonia.Application.Current?.ApplicationLifetime
            as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        // Диалоги всегда вызываются из главного окна; если его нет — отмена.
        if (owner is null) return null;

        var dialog = new ConflictDialog
        {
            Title = "Конфликт имён",
            Width = 480,
            Height = 320,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var names = conflictNames.Count <= 8
            ? string.Join(", ", conflictNames)
            : string.Join(", ", conflictNames.Take(8)) + $" … и ещё {conflictNames.Count - 8}";

        var applyAll = new CheckBox { Content = "Применить это правило ко всем остальным файлам" };

        var overwrite = new Button { Content = "Перезаписать", MinWidth = 110, IsDefault = true };
        var skip = new Button { Content = "Пропустить", MinWidth = 110 };
        var rename = new Button { Content = "Переименовать", MinWidth = 110 };
        var cancel = new Button { Content = "Отмена", MinWidth = 110, IsCancel = true };

        overwrite.Click += (_, _) => dialog.Close(new Choice(ConflictRule.Overwrite, applyAll.IsChecked == true));
        skip.Click += (_, _) => dialog.Close(new Choice(ConflictRule.Skip, applyAll.IsChecked == true));
        rename.Click += (_, _) => dialog.Close(new Choice(ConflictRule.Rename, applyAll.IsChecked == true));
        cancel.Click += (_, _) => dialog.Close(null);

        dialog.Content = new StackPanel
        {
            Spacing = 12,
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock
                {
                    Text = $"В целевом каталоге уже существуют элементы:\n{names}",
                    TextWrapping = TextWrapping.Wrap,
                },
                new TextBlock { Text = "Что сделать?" },
                applyAll,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { overwrite, skip, rename, cancel },
                },
            },
        };

        return await dialog.ShowDialog<Choice?>(owner);
    }
}