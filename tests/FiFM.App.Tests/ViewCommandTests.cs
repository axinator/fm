using System.IO;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using FiFM.Core;
using Xunit;

namespace FiFM.App.Tests;

/// <summary>
/// VIEW-09: просмотр файла (F3). Проверяет сквозную цепочку:
/// выделение в UI списка панели копируется в модель (SelectedPaths),
/// после чего ViewCommand открывает просмотрщик единственного выбранного файла.
/// Регрессия: раньше синхронизация происходила только в PointerPressed,
/// где встроенный выбор ListBox ещё не применён — SelectedPaths оставался
/// пустым и F3 «не работал».
/// </summary>
public class ViewCommandTests
{
    [AvaloniaFact]
    public void ViewCommand_OpensSingleSelectedFile()
    {
        var _ = MainWindowHeadlessTests.AppInstance.Value;

        // Реальный каталог с одним файлом — панель навигируется туда
        var dir = Path.Combine(Path.GetTempPath(), "fifm_view_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var filePath = Path.Combine(dir, "note.txt");
        File.WriteAllText(filePath, "hello");

        try
        {
            var window = new FiFM.App.MainWindow();
            try
            {
                // Привязки панелей (ItemsSource и обработчики) вешаются в OnLoaded:
                // дождаться обработки Loaded, иначе навигация будет перезатёрта
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var vm = (MainViewModel)window.DataContext;
                vm.CursorInLeftPanel = true;

                // Навигация левой панели и перестроение строк UI.
                // Нюанс: смена диска в комбобоксе дисков асинхронно навигирует
                // панель на корень диска — после первой навигации дождаться
                // всех событий диспетчера и навигировать повторно.
                var full = Path.GetFullPath(dir);
                vm.Left.Model.NavigateTo(full);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                if (vm.Left.Model.CurrentPath != full)
                    vm.Left.Model.NavigateTo(full);
                vm.Left.Refresh();

                var list = window.FindControl<ListBox>("LeftList");
                Assert.NotNull(list);

                // Индекс файла в строках панели («..» стоит первым)
                var index = vm.Left.Items.ToList().FindIndex(r => r.Entry.FullPath == filePath);
                var dump = string.Join(" | ", vm.Left.Items.Select(r => r.Entry.FullPath));
                Assert.True(index >= 0, "файл не найден: dir=" + dir + " items=[" + dump + "]");

                // Выделение в UI — эмуляция клика пользователя
                bool fired = false;
                list.SelectionChanged += (_, _) => fired = true;
                list.Selection.Select(index);
                Assert.True(fired, "SelectionChanged не вызван");
                Assert.NotNull(list.SelectedItem);
                Assert.Single(list.SelectedItems.OfType<RowModel>());

                // SelectionChanged должен синхронизировать выделение в модель
                Assert.Contains(filePath, vm.Left.Model.SelectedPaths);

                // ViewCommand должен открыть просмотрщик именно этого файла
                string? opened = null;
                vm.OpenViewerDialog = p => opened = p;
                vm.ViewCommand.Execute(null);
                Assert.Equal(filePath, opened);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { /* best effort */ }
        }
    }

    [AvaloniaFact]
    public void ViewCommand_DoesNothing_DirectoryOrNoSelection()
    {
        var _ = MainWindowHeadlessTests.AppInstance.Value;
        var window = new FiFM.App.MainWindow();
        try
        {
            var vm = (MainViewModel)window.DataContext;
            vm.CursorInLeftPanel = true;
            vm.Left.Model.SelectedPaths.Clear();

            string? opened = null;
            vm.OpenViewerDialog = p => opened = p;

            // Нет выделения — просмотр не открывается
            vm.ViewCommand.Execute(null);
            Assert.Null(opened);

            // Выделен каталог — тоже не открывается (каталог открывает Enter)
            var anyDir = vm.Left.Model.Entries.FirstOrDefault(e => e.IsDirectory && !e.IsParent);
            if (anyDir is not null)
            {
                vm.Left.Model.SelectedPaths.Add(anyDir.FullPath);
                vm.ViewCommand.Execute(null);
                Assert.Null(opened);
            }
        }
        finally
        {
            window.Close();
        }
    }
}