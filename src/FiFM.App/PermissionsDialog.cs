using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Диалог «Права файла…» (этап 14, аналог chmod в Midnight Commander /
/// свойств в Total Commander): отображение и установка Unix-прав
/// (владелец/группа/остальные: чтение/запись/исполнение).
/// Работает с удалёнными панелями (FTP/SFTP) и in-memory; для ФС без
/// поддержки прав (локальная Windows) выводит сообщение об ограничении.
/// </summary>
public sealed class PermissionsDialog : Window
{
    private readonly FileEntry _entry;
    private readonly IFileSystem _fs;
    private PermissionsService _service = new();

    // Чекбоксы прав: [группа][бит] — владелец(0), группа(1), остальные(2); R/W/X
    private readonly CheckBox[,] _bits = new CheckBox[3, 3];
    private readonly TextBox _octal = new() { MaxLength = 4, Width = 80 };
    private readonly TextBlock _symbolic = new() { FontFamily = UiHelpers.MonoFont };

    /// <summary>Создаёт диалог прав для элемента на указанной ФС.</summary>
    public PermissionsDialog(FileEntry entry, IFileSystem fs)
    {
        _entry = entry;
        _fs = fs;
        Title = $"Права — {entry.Name}";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 380;

        if (!PermissionsService.Supports(fs))
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "Эта файловая система не поддерживает Unix-права (chmod)." },
                    new TextBlock { Text = "Доступно на FTP/SFTP-подключениях и в тестах." },
                    MakeButton("Закрыть", true),
                },
            };
            return;
        }

        UnixPermissions current;
        try
        {
            current = _service.GetPermissions(fs, entry.FullPath);
        }
        catch (Exception ex)
        {
            Content = new StackPanel
            {
                Margin = new Thickness(16),
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = $"Не удалось прочитать права: {ex.Message}" },
                    MakeButton("Закрыть", true),
                },
            };
            return;
        }

        // Сетка чекбоксов: заголовок R/W/X + строки владелец/группа/остальные
        var grid = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        grid.ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto");
        grid.RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto");

        AddHeader(grid, 0, 1, "r");
        AddHeader(grid, 0, 2, "w");
        AddHeader(grid, 0, 3, "x");
        string[] groups = ["Владелец", "Группа", "Остальные"];
        for (int g = 0; g < 3; g++)
        {
            var label = new TextBlock { Text = groups[g], VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, g + 1);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);
            for (int b = 0; b < 3; b++)
            {
                var box = new CheckBox { IsChecked = HasBit(current, g, b) };
                box.IsCheckedChanged += (_, _) => RefreshDisplay();
                _bits[g, b] = box;
                Grid.SetRow(box, g + 1);
                Grid.SetColumn(box, b + 1);
                grid.Children.Add(box);
            }
        }

        // Вручную: восьмеричное число + символьный предпросмотр
        _octal.Text = current.Octal;
        _octal.TextChanged += (_, _) => RefreshFromOctal();

        var ok = MakeButton("Применить", false);
        ok.IsDefault = true;
        ok.Click += (_, _) => Apply();
        var cancel = MakeButton("Отмена", false);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(16),
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = $"Путь: {_entry.FullPath}", MaxWidth = 420, TextWrapping = TextWrapping.Wrap },
                grid,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children = { new TextBlock { Text = "Восьмеричное:", VerticalAlignment = VerticalAlignment.Center }, _octal, _symbolic },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { ok, cancel },
                },
            },
        };

        RefreshDisplay();
    }

    /// <summary>Проверяет, установлен ли бит (r/w/x) в заданной группе прав.</summary>
    private static bool HasBit(UnixPermissions p, int group, int bit)
    {
        var bits = group switch { 0 => p.Owner, 1 => p.Group, _ => p.Others };
        UnixPermissionBits mask = bit switch { 0 => UnixPermissionBits.Read, 1 => UnixPermissionBits.Write, _ => UnixPermissionBits.Execute };
        return bits.HasFlag(mask);
    }

    /// <summary>Заголовок столбца r/w/x.</summary>
    private static void AddHeader(Grid grid, int row, int col, string text)
    {
        var block = new TextBlock
        {
            Text = text,
            FontWeight = Avalonia.Media.FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        Grid.SetRow(block, row);
        Grid.SetColumn(block, col);
        grid.Children.Add(block);
    }

    /// <summary>Обновляет восьмеричное поле и символьный вид по чекбоксам.</summary>
    private void RefreshDisplay()
    {
        var perms = BuildFromChecks();
        _octal.Text = perms.Octal;
        _symbolic.Text = perms.Symbolic;
    }

    /// <summary>Собирает права из состояния чекбоксов.</summary>
    private UnixPermissions BuildFromChecks()
    {
        UnixPermissionBits Bits(int g)
        {
            var bits = UnixPermissionBits.None;
            if (_bits[g, 0].IsChecked == true) bits |= UnixPermissionBits.Read;
            if (_bits[g, 1].IsChecked == true) bits |= UnixPermissionBits.Write;
            if (_bits[g, 2].IsChecked == true) bits |= UnixPermissionBits.Execute;
            return bits;
        }
        return new UnixPermissions(Bits(0), Bits(1), Bits(2));
    }

    /// <summary>Обновляет чекбоксы по введённому восьмеричному числу.</summary>
    private void RefreshFromOctal()
    {
        if (!UnixPermissions.TryParse(_octal.Text ?? string.Empty, out var parsed)) return;
        for (int g = 0; g < 3; g++)
            for (int b = 0; b < 3; b++)
            {
                var expected = HasBit(parsed, g, b);
                if (_bits[g, b].IsChecked != expected) _bits[g, b].IsChecked = expected;
            }
        _symbolic.Text = parsed.Symbolic;
    }

    /// <summary>Применяет выбранные права к элементу и закрывает диалог.</summary>
    private void Apply()
    {
        if (!UnixPermissions.TryParse(_octal.Text ?? string.Empty, out var perms)) return;
        try
        {
            _service.SetPermissions(_fs, _entry.FullPath, perms);
            Close();
        }
        catch (Exception ex)
        {
            _symbolic.Text = "Ошибка: " + ex.Message;
        }
    }

    /// <summary>Создаёт кнопку с единым отступом.</summary>
    private static Button MakeButton(string text, bool isDefault) => new()
    {
        Content = text,
        MinWidth = 100,
        IsDefault = isDefault,
    };
}