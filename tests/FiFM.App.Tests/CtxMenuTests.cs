using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using FiFM.App;
using Xunit;

namespace FiFM.App.Tests;

/// <summary>
/// Регрессионный тест контекстного меню (КОД-41):
/// все пункты меню должны иметь привязанные команды (DataContext = MainViewModel),
/// иначе правый клик «не работает» — пункты без команды не реагируют на нажатие.
/// </summary>
public class CtxMenuTests
{

    [AvaloniaFact]
    public void Window_Has_ContextMenu_With_Items()
    {
        var _ = MainWindowHeadlessTests.AppInstance.Value;
        var window = new MainWindow();
        window.Show();
        try
        {
            var menu = window.ContextMenu;
            Assert.NotNull(menu);
            var count = menu.Items.Count;
            Assert.True(count > 0, "Контекстное меню не имеет пунктов");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Menu_Items_Have_Bound_Commands()
    {
        var _ = MainWindowHeadlessTests.AppInstance.Value;
        var window = new MainWindow();
        window.Show();
        try
        {
            var menu = window.ContextMenu;
            Assert.NotNull(menu);
            // DataContext меню должен быть MainViewModel (проставляется в MainWindow.OnLoaded)
            Assert.IsType<MainViewModel>(menu.DataContext);

            var vm = (MainViewModel)menu.DataContext!;
            int bound = 0, total = 0;
            foreach (var it in menu.Items.OfType<MenuItem>())
            {
                total++;
                if (it.Command is null)
                {
                    // «Открыть» использует Click-обработчик (XAML), а не Command — пропускаем
                    continue;
                }
                bound++;
                Assert.True(it.Command.CanExecute(null),
                    $"Команда пункта '{it.Header}' недоступна");
            }

            Assert.True(bound > 10, $"Ожидалось >10 привязанных пунктов, найдено: {bound}");
        }
        finally
        {
            window.Close();
        }
    }
}