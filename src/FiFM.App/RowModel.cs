using Avalonia.Media;
using FiFM.Core;

namespace FiFM.App;

/// <summary>
/// Строка панели для отображения: обёртка над <see cref="FileEntry"/>
/// с вычисляемыми текстами ячеек и цветом подсветки по правилам.
/// </summary>
public sealed class RowModel
{
    /// <summary>Создаёт строку панели для элемента.</summary>
    public RowModel(FileEntry entry)
    {
        Entry = entry;
        IconGlyph = entry.Icon;
        NameText = entry.IsParent ? ".." : entry.Name;
        SizeText = entry.SizeText;
        ModifiedText = entry.Modified == default ? string.Empty
            : entry.Modified.ToString(ColumnTextResolver.DateFormat);
    }

    /// <summary>Исходный элемент файловой системы.</summary>
    public FileEntry Entry { get; }

    /// <summary>Символ-иконка по типу файла (глиф категории, UI-02).</summary>
    public string IconGlyph { get; }

    private IImage? _iconSource;
    private bool _iconLoaded;

    /// <summary>
    /// Настоящая иконка файла (исполняемые на Windows) или null —
    /// тогда отображается глиф <see cref="IconGlyph"/>. Вычисляется лениво:
    /// извлечение происходит только при показе строки, а не при сканировании.
    /// </summary>
    public IImage? IconSource
    {
        get
        {
            if (!_iconLoaded)
            {
                _iconLoaded = true;
                _iconSource = IconService.TryGetRealIcon(Entry);
            }
            return _iconSource;
        }
    }

    /// <summary>Текст имени (для столбца «Имя»).</summary>
    public string NameText { get; }

    /// <summary>Текст размера (для столбца «Размер»).</summary>
    public string SizeText { get; }

    /// <summary>Текст даты изменения (для столбца «Изменён»).</summary>
    public string ModifiedText { get; }

    /// <summary>Цвет подсветки имени (#RRGGBB); null — цвет по умолчанию.</summary>
    public Avalonia.Media.Color? Foreground { get; set; }

    /// <summary>Текст ячейки заданного столбца (используется динамическим шаблоном).</summary>
    public string ColumnText(ColumnKind kind) => ColumnTextResolver.Resolve(kind, Entry);
}