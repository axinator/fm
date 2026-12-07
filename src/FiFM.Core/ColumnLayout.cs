namespace FiFM.Core;

/// <summary>Типы столбцов панелей (настраиваемый список, стиль TC «columns file»).</summary>
public enum ColumnKind
{
    /// <summary>Имя (с иконкой).</summary>
    Name,

    /// <summary>Размер (для каталогов — «&lt;DIR&gt;»).</summary>
    Size,

    /// <summary>Дата изменения.</summary>
    Modified,

    /// <summary>Расширение имени.</summary>
    Extension,

    /// <summary>Атрибуты (скрытый, только чтение, системный…).</summary>
    Attributes,
}

/// <summary>Настройка одного столбца панели: видимость, заголовок, ширина.</summary>
public sealed class ColumnModel
{
    /// <summary>Тип столбца.</summary>
    public ColumnKind Kind { get; set; }

    /// <summary>Заголовок столбца (отображается в шапке).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Ширина столбца в пикселах; 0 — автоматическая (растягивается).</summary>
    public int Width { get; set; }

    /// <summary>Показывать ли столбец.</summary>
    public bool Visible { get; set; } = true;

    /// <summary>Глубокая копия (для конфигурации).</summary>
    public ColumnModel Clone() => new()
    {
        Kind = Kind,
        Title = Title,
        Width = Width,
        Visible = Visible,
    };
}

/// <summary>
/// Раскладка столбцов панели: порядок, видимость, заголовки, ширины.
/// Изменения применяются через событие <see cref="Changed"/>.
/// </summary>
public sealed class ColumnLayout
{
    /// <summary>Типы столбцов, отсутствующие в наборе, добавляются автоматически.</summary>
    private static readonly ColumnKind[] AllKinds =
        [ColumnKind.Name, ColumnKind.Size, ColumnKind.Modified, ColumnKind.Extension, ColumnKind.Attributes];

    private readonly List<ColumnModel> _columns = [];

    /// <summary>Событие: раскладка изменилась (нужно перестроить UI).</summary>
    public event Action? Changed;

    /// <summary>Столбцы в порядке отображения (копия списка).</summary>
    public IReadOnlyList<ColumnModel> Columns => _columns;

    /// <summary>Создаёт раскладку по умолчанию: имя, размер, дата.</summary>
    public ColumnLayout() : this(DefaultColumns()) { }

    /// <summary>Создаёт раскладку из заданного набора столбцов.</summary>
    public ColumnLayout(IEnumerable<ColumnModel> columns)
    {
        foreach (var c in columns)
        {
            // Дубликаты типов столбцов пропускаем
            if (_columns.Any(x => x.Kind == c.Kind)) continue;
            _columns.Add(c);
        }
        // Добавляем обязательные столбцы, отсутствующие в наборе
        foreach (var kind in AllKinds)
        {
            if (!_columns.Any(c => c.Kind == kind) && kind is ColumnKind.Name or ColumnKind.Size or ColumnKind.Modified)
                _columns.Add(new ColumnModel { Kind = kind, Title = DefaultTitle(kind), Visible = true });
        }
    }

    /// <summary>Значения заголовков по умолчанию.</summary>
    public static string DefaultTitle(ColumnKind kind) => kind switch
    {
        ColumnKind.Name => "Имя",
        ColumnKind.Size => "Размер",
        ColumnKind.Modified => "Изменён",
        ColumnKind.Extension => "Расширение",
        ColumnKind.Attributes => "Атрибуты",
        _ => kind.ToString(),
    };

    /// <summary>Стандартный набор столбцов (имя, размер, дата).</summary>
    public static List<ColumnModel> DefaultColumns() =>
    [
        new() { Kind = ColumnKind.Name, Title = DefaultTitle(ColumnKind.Name), Width = 0 },
        new() { Kind = ColumnKind.Size, Title = DefaultTitle(ColumnKind.Size), Width = 90 },
        new() { Kind = ColumnKind.Modified, Title = DefaultTitle(ColumnKind.Modified), Width = 130 },
    ];

    /// <summary>Видимые столбцы в порядке отображения.</summary>
    public IEnumerable<ColumnModel> VisibleColumns => _columns.Where(c => c.Visible);

    /// <summary>Столбец заданного типа или null (столбец может отсутствовать в наборе).</summary>
    public ColumnModel? Find(ColumnKind kind) => _columns.FirstOrDefault(c => c.Kind == kind);

    /// <summary>Индекс столбца заданного типа в списке или -1.</summary>
    public int FindIndex(ColumnKind kind) => _columns.FindIndex(c => c.Kind == kind);

    /// <summary>Включить/выключить столбец; имя не может быть скрыт полностью.</summary>
    public void SetVisible(ColumnKind kind, bool visible)
    {
        var col = Find(kind);
        if (col is null) return;
        if (!visible && kind == ColumnKind.Name) return; // имя обязательно
        if (col.Visible == visible) return;
        col.Visible = visible;
        Changed?.Invoke();
    }

    /// <summary>Перемещает столбец вверх (-1) или вниз (+1) в списке.</summary>
    public void Move(ColumnKind kind, int step)
    {
        var index = _columns.FindIndex(c => c.Kind == kind);
        var target = index + step;
        if (index < 0 || target < 0 || target >= _columns.Count) return;
        (_columns[index], _columns[target]) = (_columns[target], _columns[index]);
        Changed?.Invoke();
    }

    /// <summary>Заменяет заголовок и ширину столбца.</summary>
    public void SetProperties(ColumnKind kind, string title, int width)
    {
        var col = Find(kind);
        if (col is null) return;
        if (col.Title == title && col.Width == width) return;
        col.Title = title;
        col.Width = Math.Max(0, width);
        Changed?.Invoke();
    }
}

/// <summary>Форматирование значения столбца для отображения (ядро — без UI).</summary>
public static class ColumnTextResolver
{
    /// <summary>Формат даты в столбце «Изменён».</summary>
    public const string DateFormat = "dd.MM.yyyy HH:mm";

    /// <summary>Возвращает текст ячейки столбца для элемента.</summary>
    public static string Resolve(ColumnKind kind, FileEntry entry) => kind switch
    {
        ColumnKind.Name => entry.IsParent ? ".." : entry.Name,
        ColumnKind.Size => entry.SizeText,
        ColumnKind.Modified => entry.Modified == default ? string.Empty : entry.Modified.ToString(DateFormat),
        ColumnKind.Extension => Path.GetExtension(entry.IsParent ? string.Empty : entry.Name),
        ColumnKind.Attributes => FormatAttributes(entry),
        _ => string.Empty,
    };

    /// <summary>Перечисляет атрибуты элемента по-русски («скрытый, архивный»).</summary>
    public static string FormatAttributes(FileEntry entry)
    {
        if (entry.IsDirectory) return "каталог";
        var names = new List<string>();
        if ((entry.Attributes & FileAttributes.Hidden) != 0) names.Add("скрытый");
        if ((entry.Attributes & FileAttributes.ReadOnly) != 0) names.Add("только чтение");
        if ((entry.Attributes & FileAttributes.System) != 0) names.Add("системный");
        if ((entry.Attributes & FileAttributes.Archive) != 0) names.Add("архивный");
        return names.Count == 0 ? "обычный" : string.Join(", ", names);
    }
}