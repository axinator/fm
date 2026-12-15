namespace FiFM.Core;

/// <summary>
/// Кнопка пользовательской панели (CMD-04): подпись на кнопке и шаблон
/// команды с плейсхолдерами (см. <see cref="CommandPlaceholders"/>).
/// Хранится в конфигурации (config.json → ButtonBar).
/// </summary>
public sealed class ButtonBarEntry
{
    /// <summary>Подпись на кнопке.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Шаблон команды с плейсхолдерами (%p, %f, %n, %e).</summary>
    public string Template { get; set; } = string.Empty;

    /// <summary>Всплывающая подсказка (необязательно).</summary>
    public string ToolTip { get; set; } = string.Empty;

    /// <summary>Копия записи (для сохранения конфигурации).</summary>
    public ButtonBarEntry Clone() => new() { Name = Name, Template = Template, ToolTip = ToolTip };
}

/// <summary>
/// Сервис панели кнопок пользователя (CMD-04): управление списком кнопок
/// (добавление, изменение, удаление, перемещение) и построение команды
/// с раскрытием плейсхолдеров активной панели.
/// </summary>
public sealed class ButtonBarService
{
    /// <summary>Максимальное число кнопок на панели (защита от переполнения).</summary>
    public const int MaxButtons = 20;

    private readonly List<ButtonBarEntry> _entries;

    /// <summary>Создаёт сервис; initial — начальное содержимое панели (копируется).</summary>
    public ButtonBarService(IEnumerable<ButtonBarEntry>? initial = null)
    {
        _entries = initial is null ? [] : [.. initial.Select(e => e.Clone())];
    }

    /// <summary>Текущие кнопки панели.</summary>
    public IReadOnlyList<ButtonBarEntry> Entries => _entries;

    /// <summary>Число кнопок на панели.</summary>
    public int Count => _entries.Count;

    /// <summary>
    /// Добавляет кнопку в конец панели.
    /// </summary>
    /// <exception cref="ArgumentException">Пустая подпись или шаблон.</exception>
    /// <exception cref="InvalidOperationException">Панель заполнена (<see cref="MaxButtons"/>).</exception>
    public void Add(string name, string template, string toolTip = "")
    {
        Validate(name, template);
        if (_entries.Count >= MaxButtons)
            throw new InvalidOperationException($"Панель кнопок заполнена (максимум {MaxButtons}).");
        _entries.Add(new ButtonBarEntry { Name = name.Trim(), Template = template.Trim(), ToolTip = toolTip });
    }

    /// <summary>Изменяет кнопку по индексу.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Индекс вне диапазона.</exception>
    public void Update(int index, string name, string template, string toolTip = "")
    {
        Validate(name, template);
        if ((uint)index >= (uint)_entries.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Индекс кнопки вне диапазона.");
        var entry = _entries[index];
        entry.Name = name.Trim();
        entry.Template = template.Trim();
        entry.ToolTip = toolTip;
    }

    /// <summary>Удаляет кнопку по индексу.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Индекс вне диапазона.</exception>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)_entries.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Индекс кнопки вне диапазона.");
        _entries.RemoveAt(index);
    }

    /// <summary>Перемещает кнопку на одну позицию вверх/вниз (shift −1/+1).</summary>
    /// <exception cref="ArgumentOutOfRangeException">Индекс вне диапазона.</exception>
    public void Move(int index, int shift)
    {
        if ((uint)index >= (uint)_entries.Count)
            throw new ArgumentOutOfRangeException(nameof(index), index, "Индекс кнопки вне диапазона.");
        var target = index + shift;
        if (shift != 0 && (target < 0 || target >= _entries.Count)) return; // упор панели
        if (target == index) return;
        (_entries[index], _entries[target]) = (_entries[target], _entries[index]);
    }

    /// <summary>Строит команду кнопки с раскрытием плейсхолдеров активной панели.</summary>
    public string BuildCommand(ButtonBarEntry entry, string directory, string? selectedFile)
        => CommandPlaceholders.Expand(entry.Template, directory, selectedFile);

    private static void Validate(string name, string template)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Подпись кнопки не может быть пустой.", nameof(name));
        if (string.IsNullOrWhiteSpace(template)) throw new ArgumentException("Шаблон команды не может быть пустым.", nameof(template));
    }
}