using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Горячие клавиши…» (UI-03, этап 25, аналог Options→Keyboard
/// в Total Commander): список команд с текущими жестами, переназначение
/// жеста, поиск конфликтов, именованные пресеты и сброс к значениям
/// по умолчанию. Изменения применяются к переданному реестру сразу;
/// при отмене переопределения восстанавливаются по снимку.
/// </summary>
public sealed class HotkeysDialog : Window
{
    private readonly HotkeyRegistry _registry;

    // Снимок переопределений на момент открытия (для отмены)
    private readonly Dictionary<string, string> _snapshot;

    private readonly ListBox _list = new() { MinHeight = 260 };
    private readonly TextBox _search = new() { PlaceholderText = "Поиск по названию, id или жесту…" };
    private readonly TextBox _gesture = new() { MaxLength = 40, PlaceholderText = "Например: Ctrl+Shift+F" };
    private readonly TextBlock _conflicts = new()
    {
        Foreground = Brushes.Firebrick,
        TextWrapping = TextWrapping.Wrap,
        MaxWidth = 520,
    };
    private readonly ListBox _presets = new() { MinHeight = 60, MaxHeight = 120 };
    private readonly TextBox _presetName = new() { PlaceholderText = "Имя пресета", MaxLength = 60 };
    private HotkeyBinding? _selected;

    // Флаг успешного применения (для отката переопределений при отмене)
    private bool _applied;

    /// <summary>
    /// Создаёт диалог редактирования горячих клавиш поверх реестра.
    /// </summary>
    public HotkeysDialog(HotkeyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
        _snapshot = registry.ExportOverrides();

        Title = "Горячие клавиши";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 560;

        // Восстановить переопределения при отмене/закрытии без применения
        Closing += (_, _) =>
        {
            if (!_applied)
                _registry.ImportOverrides(_snapshot);
        };

        // Список команд: название + моноширинный жест; фильтр поиском
        _list.ItemTemplate = new FuncDataTemplate<HotkeyBinding>((item, _) => new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            MinWidth = 480,
            Children =
            {
                new TextBlock { Text = item.Title, Margin = new Thickness(2, 1) },
                new TextBlock
                {
                    Text = item.Gesture,
                    FontFamily = UiHelpers.MonoFont,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Margin = new Thickness(8, 1, 2, 1),
                },
            },
        });
        _list.SelectionChanged += (_, _) => OnSelectionChanged();
        _search.TextChanged += (_, _) => RefreshList();

        // Поле жеста: ручное редактирование с проверкой формата
        _gesture.TextChanged += (_, _) => ValidateGesturePreview();

        var assign = MakeButton("Назначить", false);
        assign.IsDefault = true;
        assign.Click += (_, _) => AssignGesture();
        var reset = MakeButton("Сбросить", false);
        reset.Click += (_, _) => ResetSelected();
        var resetAll = MakeButton("Сбросить всё", false);
        resetAll.Click += (_, _) =>
        {
            _registry.ResetAll();
            RefreshAll();
        };

        // Пресеты: сохранить текущие переопределения, применить, удалить
        var presetSave = MakeButton("Сохранить", false);
        presetSave.Click += (_, _) => SavePreset();
        var presetApply = MakeButton("Применить", false);
        presetApply.Click += (_, _) => ApplyPreset();
        var presetDelete = MakeButton("Удалить", false);
        presetDelete.Click += (_, _) => DeletePreset();

        var ok = MakeButton("ОК", true);
        ok.Click += (_, _) =>
        {
            _applied = true;
            Close(true);
        };
        var cancel = MakeButton("Отмена", false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 8,
            Children =
            {
                _search,
                _list,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children =
                    {
                        new TextBlock { Text = "Жест:", VerticalAlignment = VerticalAlignment.Center },
                        _gesture,
                        assign,
                        reset,
                        resetAll,
                    },
                },
                _conflicts,
                new TextBlock { Text = "Пресеты переопределений:" },
                _presets,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { _presetName, presetSave, presetApply, presetDelete },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { ok, cancel },
                },
            },
        };

        RefreshAll();
    }

    /// <summary>Перестроить список команд с учётом фильтра поиска.</summary>
    private void RefreshList()
    {
        var query = (_search.Text ?? string.Empty).Trim();
        List<HotkeyBinding> filtered = query.Length == 0
            ? _registry.Current
            : [.. _registry.Current.Where(b =>
                b.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                b.Gesture.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                b.CommandId.Contains(query, StringComparison.OrdinalIgnoreCase))];

        // Сохранить выделение после перестроения (если команда ещё видна)
        var selectedId = _selected?.CommandId;
        _list.ItemsSource = filtered;
        if (selectedId is not null)
            _list.SelectedItem = filtered.FirstOrDefault(b => b.CommandId == selectedId);
        if (_list.SelectedItem is null)
            OnSelectionChanged();
    }

    /// <summary>Обновить поле жеста и список конфликтов.</summary>
    private void RefreshAll()
    {
        RefreshList();
        RefreshPresets();
        RefreshConflicts();
    }

    private void OnSelectionChanged()
    {
        _selected = _list.SelectedItem as HotkeyBinding;
        _gesture.Text = _selected?.Gesture ?? string.Empty;
        ValidateGesturePreview();
    }

    /// <summary>Показать конфликты жестов (если есть).</summary>
    private void RefreshConflicts()
    {
        var conflicts = _registry.FindConflicts();
        if (conflicts.Count == 0)
        {
            _conflicts.Text = string.Empty;
            return;
        }

        var sb = new StringBuilder("Конфликты жестов: ");
        foreach (var gesture in conflicts)
        {
            var titles = _registry.Current
                .Where(b => b.Gesture == gesture)
                .Select(b => b.Title);
            sb.Append(gesture).Append(" (").Append(string.Join(", ", titles)).Append("); ");
        }
        _conflicts.Text = sb.ToString().TrimEnd(' ', ';');
    }

    private void RefreshPresets()
    {
        _presets.ItemsSource = _registry.PresetNames;
    }

    /// <summary>Подсветить некорректный формат жеста в поле ввода.</summary>
    private void ValidateGesturePreview()
    {
        if (_selected is null)
            return;
        var text = (_gesture.Text ?? string.Empty).Trim();
        _gesture.BorderBrush = text.Length == 0 || HotkeyRegistry.IsValidGesture(text)
            ? null
            : Brushes.Firebrick;
    }

    /// <summary>Назначить жест выбранной команде (пустой — снять переопределение).</summary>
    private void AssignGesture()
    {
        if (_selected is null)
            return;
        var text = (_gesture.Text ?? string.Empty).Trim();
        if (text.Length > 0 && !HotkeyRegistry.IsValidGesture(text))
        {
            _conflicts.Text = "Неверный формат жеста: используйте вид «Ctrl+Shift+Клавиша».";
            return;
        }

        _registry.SetGesture(_selected.CommandId, text);
        RefreshAll();
    }

    /// <summary>Снять переопределение выбранной команды.</summary>
    private void ResetSelected()
    {
        if (_selected is null)
            return;
        _registry.Reset(_selected.CommandId);
        RefreshAll();
    }

    private void SavePreset()
    {
        var name = (_presetName.Text ?? string.Empty).Trim();
        if (name.Length == 0)
            return;
        try
        {
            _registry.SavePreset(name);
        }
        catch (ArgumentException)
        {
            return; // имя из одних пробелов — игнорируем
        }
        _presetName.Text = string.Empty;
        RefreshPresets();
    }

    private void ApplyPreset()
    {
        if (_presets.SelectedItem is not string name)
            return;
        _registry.ApplyPreset(name);
        RefreshAll();
    }

    private void DeletePreset()
    {
        if (_presets.SelectedItem is not string name)
            return;
        _registry.DeletePreset(name);
        RefreshPresets();
    }

    private static Button MakeButton(string text, bool isDefault) => new()
    {
        Content = text,
        IsDefault = isDefault,
        MinWidth = 90,
        Margin = new Thickness(2, 0, 2, 0),
    };
}