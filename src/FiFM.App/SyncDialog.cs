using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог синхронизации каталогов (F10, аналог TC Sync dirs):
/// сравнение левого и правого каталогов, выбор направления и
/// выполнение копирования отмеченных элементов.
/// </summary>
public sealed class SyncDialog : Window
{
    /// <summary>ФС левого каталога (SYNC-04: может быть удалённой).</summary>
    private readonly IFileSystem _leftFs;

    /// <summary>ФС правого каталога (SYNC-04: может быть удалённой).</summary>
    private readonly IFileSystem _rightFs;
    private readonly TextBox _left = new() { PlaceholderText = "Левый каталог" };
    private readonly TextBox _right = new() { PlaceholderText = "Правый каталог" };
    private readonly ComboBox _direction = new();
    private readonly CheckBox _compareContent = new() { Content = "Сравнивать содержимое файлов" };
    private readonly ListBox _list = new() { MinWidth = 640, MinHeight = 320 };
    private readonly Button _syncButton = new() { Content = "Синхронизировать", MinWidth = 140, IsEnabled = false };
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 4, 0, 0) };

    private readonly List<SyncDiffItem> _items = [];
    private readonly SyncProfileStore _profiles = new();
    private readonly AppConfig _config;
    private readonly ComboBox _profileBox = new() { MinWidth = 160 };

    /// <summary>Создаёт диалог синхронизации: каждая панель обслуживается
    /// своей файловой системой (SYNC-04: локальная ↔ удалённая).</summary>
    public SyncDialog(
        IFileSystem leftFs, IFileSystem rightFs,
        string leftPath, string rightPath,
        AppConfig config)
    {
        _leftFs = leftFs;
        _rightFs = rightFs;
        _config = config;
        Title = "Синхронизация каталогов";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _left.Text = leftPath;
        _right.Text = rightPath;

        // Профили синхронизации (SYNC-03): загрузка из конфигурации
        _profiles.LoadFromJson(config.SyncProfilesJson);
        _profileBox.ItemsSource = _profiles.Profiles.Select(p => p.Name).ToList();
        _direction.ItemsSource = new[]
        {
            "Слева направо",
            "Справа налево",
            "В обе стороны",
            "Зеркало: слева направо (лишние справа удалить)",
            "Зеркало: справа налево (лишние слева удалить)",
        };
        _direction.SelectedIndex = 0;
        _direction.MinWidth = 160;

        var compare = new Button { Content = "Сравнить", MinWidth = 100, IsDefault = true };
        compare.Click += (_, _) => Compare();

        _syncButton.Click += async (_, _) => await SyncAsync();
        var cancel = new Button { Content = "Отмена", MinWidth = 100, IsCancel = true };

        var pathPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 12, 12, 0) };
        pathPanel.Children.Add(new TextBlock { Text = "Левый:", VerticalAlignment = VerticalAlignment.Center });
        pathPanel.Children.Add(_left);
        pathPanel.Children.Add(new TextBlock { Text = "Правый:", VerticalAlignment = VerticalAlignment.Center });
        pathPanel.Children.Add(_right);

        var dirPanel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8, 12, 0) };
        dirPanel.Children.Add(new TextBlock { Text = "Профиль:", VerticalAlignment = VerticalAlignment.Center });
        dirPanel.Children.Add(_profileBox);
        dirPanel.Children.Add(MakeButton("Применить профиль", ApplyProfile));
        dirPanel.Children.Add(MakeButton("Сохранить как…", SaveProfileAs));
        dirPanel.Children.Add(MakeButton("Экспорт отчёта", ExportReport));

        var dirPanel2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12, 8, 12, 0) };
        dirPanel2.Children.Add(new TextBlock { Text = "Направление:", VerticalAlignment = VerticalAlignment.Center });
        dirPanel2.Children.Add(_direction);
        dirPanel2.Children.Add(_compareContent);
        dirPanel2.Children.Add(compare);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 8, 0, 0),
        };
        buttons.Children.Add(_syncButton);
        buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 4 };
        panel.Children.Add(pathPanel);
        panel.Children.Add(dirPanel);
        panel.Children.Add(dirPanel2);
        panel.Children.Add(new TextBlock { Text = "Элементы синхронизации (отметьте нужные):", Margin = new Thickness(0, 8, 0, 0) });
        panel.Children.Add(_list);
        panel.Children.Add(_status);
        panel.Children.Add(buttons);
        Content = panel;
    }

    /// <summary>Создаёт кнопку с русским текстом (единый стиль панелей).</summary>
    private static Button MakeButton(string text, Action onClick)
    {
        var button = new Button { Content = text, MinWidth = 120 };
        button.Click += (_, _) => onClick();
        return button;
    }

    /// <summary>Применяет выбранный профиль: пути, направление, сравнение содержимого.</summary>
    private void ApplyProfile()
    {
        var name = _profileBox.SelectedItem as string;
        if (name is null) return;
        var profile = _profiles.Profiles.FirstOrDefault(
            p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        if (profile is null) return;

        _left.Text = profile.LeftPath;
        _right.Text = profile.RightPath;
        _direction.SelectedIndex = Math.Clamp(profile.DirectionIndex, 0, _direction.Items.Count - 1);
        _compareContent.IsChecked = profile.CompareContent;
        _status.Text = $"Профиль «{profile.Name}» применён";
    }

    /// <summary>Сохраняет текущие параметры как новый профиль или обновляет выбранный.</summary>
    private void SaveProfileAs()
    {
        var name = _profileBox.SelectedItem as string;
        if (string.IsNullOrWhiteSpace(name))
        {
            _status.Text = "Выберите имя профиля или введите новое в поле «Профиль»";
            return;
        }
        var profile = new SyncProfile
        {
            Name = name,
            LeftPath = (_left.Text ?? string.Empty).Trim(),
            RightPath = (_right.Text ?? string.Empty).Trim(),
            DirectionIndex = _direction.SelectedIndex,
            CompareContent = _compareContent.IsChecked == true,
        };
        var existing = _profiles.Profiles.Any(
            p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        var result = existing ? _profiles.Update(profile) : _profiles.Add(profile);
        _status.Text = result.Succeeded
            ? $"Профиль «{name}» {(existing ? "обновлён" : "сохранен")}"
            : string.Join("; ", result.Errors);
        RefreshProfileList();
    }

    /// <summary>Перезаполняет ComboBox профилей из хранилища.</summary>
    private void RefreshProfileList()
    {
        var selected = _profileBox.SelectedItem as string;
        _profileBox.ItemsSource = _profiles.Profiles.Select(p => p.Name).ToList();
        _profileBox.SelectedItem = selected;
    }

    /// <summary>Экспортирует последний результат сравнения в текстовый отчёт (SYNC-03).</summary>
    private void ExportReport()
    {
        if (_items.Count == 0)
        {
            _status.Text = "Сначала выполните сравнение — отчёт пуст";
            return;
        }
        var left = (_left.Text ?? string.Empty).Trim();
        var right = (_right.Text ?? string.Empty).Trim();
        var text = SyncProfileStore.ExportReport(
            _items, left, right, $"Отчёт синхронизации ({DateTime.Now:yyyy-MM-dd HH:mm:ss})");
        _ = ExportReportAsync(text);
    }

    /// <summary>Сохраняет отчёт через системный диалог сохранения файла.</summary>
    private async System.Threading.Tasks.Task ExportReportAsync(string text)
    {
        var storage = Avalonia.Controls.TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            _status.Text = "Диалог сохранения недоступен";
            return;
        }

        try
        {
            var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = "Экспорт отчёта синхронизации",
                SuggestedFileName = $"sync-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
                DefaultExtension = "txt",
                FileTypeChoices =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("Текстовый отчёт") { Patterns = ["*.txt"] },
                ],
            });
            if (file is null) return;

            var path = file.TryGetLocalPath() ?? file.Path.LocalPath;
            await System.IO.File.WriteAllTextAsync(path, text, System.Text.Encoding.UTF8);
            _status.Text = $"Отчёт сохранён: {path}";
        }
        catch (Exception ex)
        {
            _status.Text = $"Не удалось сохранить отчёт: {ex.Message}";
        }
    }

    /// <summary>Возвращает JSON профилей для сохранения в конфигурацию (SYNC-03).</summary>
    public string ExportProfilesJson() => _profiles.SaveToJson();

    /// <summary>Запускает сравнение каталогов и заполняет список чекбоксов.</summary>
    private void Compare()
    {
        var left = (_left.Text ?? string.Empty).Trim();
        var right = (_right.Text ?? string.Empty).Trim();

        // Архивная панель (SYNC-04): синхронизация с архивом не поддерживается
        if (FiFM.Core.Archives.ArchivePath.IsArchive(left) ||
            FiFM.Core.Archives.ArchivePath.IsArchive(right))
        {
            _status.Text = "Синхронизация с архивной панелью не поддерживается — " +
                           "откройте архив на диске и синхронизируйте каталоги";
            _items.Clear();
            _list.Items.Clear();
            _syncButton.IsEnabled = false;
            return;
        }

        if (!_leftFs.IsDirectory(left) || !_rightFs.IsDirectory(right))
        {
            _status.Text = "Оба каталога должны существовать";
            _items.Clear();
            _list.Items.Clear();
            _syncButton.IsEnabled = false;
            return;
        }

        var options = new SyncCompareOptions(CompareContent: _compareContent.IsChecked == true);
        _items.Clear();
        _items.AddRange(new DirectoryComparator(_leftFs, _rightFs).Compare(left, right, options));

        _list.Items.Clear();
        foreach (var item in _items)
        {
            // Идентичные элементы по умолчанию не отмечены — их нечего копировать
            var box = new CheckBox { Content = Format(item), IsChecked = item.State != SyncItemState.Identical };
            box.Tag = item;
            _list.Items.Add(box);
        }

        _status.Text = _items.Count == 0
            ? "Каталоги пустые или идентичны"
            : $"Найдено элементов: {_items.Count}";
        _syncButton.IsEnabled = _items.Count > 0;
    }

    /// <summary>Форматирует элемент для отображения в списке.</summary>
    private static string Format(SyncDiffItem item)
    {
        var state = item.State switch
        {
            SyncItemState.OnlyLeft => "[только слева]",
            SyncItemState.OnlyRight => "[только справа]",
            SyncItemState.Differs => "[отличается]",
            _ => "[идентичен]",
        };
        var size = item.IsDirectory ? "" : $" ({item.LeftSize}/{item.RightSize} б)";
        return $"{state} {item.RelativePath}{size}";
    }

    /// <summary>Выполняет синхронизацию отмеченных элементов.</summary>
    private async Task SyncAsync()
    {
        var selected = _list.Items.OfType<CheckBox>()
            .Where(b => b.IsChecked == true && b.Tag is SyncDiffItem item)
            .Select(b => (SyncDiffItem)b.Tag!)
            .ToList();
        if (selected.Count == 0)
        {
            _status.Text = "Не отмечено ни одного элемента";
            return;
        }

        var direction = _direction.SelectedIndex switch
        {
            1 => SyncDirection.RightToLeft,
            2 => SyncDirection.Both,
            3 => SyncDirection.MirrorLeftToRight,
            4 => SyncDirection.MirrorRightToLeft,
            _ => SyncDirection.LeftToRight,
        };

        var plan = FileSyncPlanner.Plan(selected, direction);
        if (plan.Count == 0)
        {
            _status.Text = "Нет элементов для копирования при выбранном направлении";
            return;
        }

        // Зеркало (SYNC-01): удаления требуют отдельного подтверждения
        var deletes = plan.Count(e =>
            e.Action is SyncAction.DeleteFromLeft or SyncAction.DeleteFromRight);
        var message = deletes > 0
            ? $"Будет выполнено действий: {plan.Count}, из них УДАЛЕНИЕ элементов приёмника: {deletes}.\nУдалённые элементы восстановить нельзя. Продолжить?"
            : $"Будет выполнено действий: {plan.Count}. Продолжить?";
        var ok = await UiHelpers.ConfirmRelativeTo(this, "Синхронизация", message);
        if (!ok) return;

        var result = new FileSyncExecutor(_leftFs, _rightFs).Execute(
            (_left.Text ?? string.Empty).Trim(), (_right.Text ?? string.Empty).Trim(), plan);
        _status.Text = result.Succeeded
            ? $"Готово: выполнено {result.ProcessedCount} действий"
            : $"Выполнено {result.ProcessedCount}, ошибок: {result.Errors.Count}";
        if (!result.Succeeded)
            await UiHelpers.ConfirmRelativeTo(this, "Синхронизация", string.Join("\n", result.Errors.Take(5)));
    }
}