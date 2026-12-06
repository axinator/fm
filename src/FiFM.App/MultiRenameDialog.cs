using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог массового переименования (Ctrl+M) в стиле TC Multi-Rename:
/// шаблон имени с токенами {n}, {name}, {ext}; предпросмотр «старое → новое»;
/// применяет план только после явного нажатия кнопки.
/// </summary>
public sealed class MultiRenameDialog : Window
{
    private readonly MainViewModel _vm;
    private readonly FileOperations _ops;

    private readonly TextBox _template = new() { Text = "{n}", MinWidth = 320 };
    private readonly TextBox _startNumber = new() { Text = "1", MinWidth = 60 };
    private readonly TextBlock _errorText = new() { Foreground = Avalonia.Media.Brushes.OrangeRed };
    private readonly ObservableCollection<string> _preview = new();
    private readonly ListBox _previewList = new();

    private IReadOnlyList<RenamePlanItem> _plan = Array.Empty<RenamePlanItem>();

    public MultiRenameDialog(MainViewModel vm, FileOperations ops)
    {
        _vm = vm;
        _ops = ops;

        Title = "Массовое переименование (Ctrl+M)";
        Width = 560;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _previewList.ItemsSource = _preview;

        _template.TextChanged += (_, _) => RebuildPlan();
        _startNumber.TextChanged += (_, _) => RebuildPlan();

        var form = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        form.Children.Add(new TextBlock { Text = "Шаблон:", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        form.Children.Add(_template);
        form.Children.Add(new TextBlock { Text = "Старт №:", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        form.Children.Add(_startNumber);

        var apply = new Button { Content = "Переименовать", MinWidth = 120 };
        apply.Click += (_, _) => ApplyPlan();
        var cancel = new Button { Content = "Отмена", MinWidth = 80, IsCancel = true };
        cancel.Click += (_, _) => Close();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        buttons.Children.Add(apply);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Spacing = 10, Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = "Токены: {n} — номер, {name} — имя, {ext} — расширение." });
        panel.Children.Add(form);
        panel.Children.Add(_previewList);
        panel.Children.Add(_errorText);
        panel.Children.Add(buttons);
        Content = panel;

        RebuildPlan();
    }

    /// <summary>Перестраивает план переименования и предпросмотр.</summary>
    private void RebuildPlan()
    {
        _preview.Clear();
        _plan = Array.Empty<RenamePlanItem>();

        var files = _vm.Active.Model.SelectedPaths.Count > 0
            ? _vm.Active.Model.SelectedPaths.Select(ResolveSelected).Where(e => e is not null).Select(e => e!).ToList()
            : _vm.Active.Model.Entries;

        if (!int.TryParse(_startNumber.Text, out var start) || start < 0) start = 1;
        var result = MultiRenamePlanner.Build(files, _template.Text ?? "", start);
        _plan = result.Plan;

        foreach (var item in result.Plan)
            _preview.Add($"{item.OldName}  →  {item.NewName}");
        _errorText.Text = result.Errors.Count > 0 ? string.Join("\n", result.Errors) : "";
    }

    /// <summary>Применяет план; после успеха обновляет панели и закрывает диалог.</summary>
    private void ApplyPlan()
    {
        if (_plan.Count == 0) return;
        var result = MultiRenamePlanner.Apply(_ops, _plan);
        _errorText.Text = result.Succeeded
            ? $"Переименовано: {result.ProcessedCount}"
            : string.Join("\n", result.Errors);
        if (result.Succeeded)
        {
            _vm.UpdateAll();
            Close();
        }
    }

    /// <summary>Находит выбранный элемент в списке панели по пути.</summary>
    private FileEntry? ResolveSelected(string path) =>
        _vm.Active.Model.Entries.FirstOrDefault(e =>
            string.Equals(e.FullPath, path,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
}
