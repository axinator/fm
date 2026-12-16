namespace FiFM.Core;

/// <summary>
/// Модель элемента файловой системы (файл или каталог),
/// отображаемая в панелях файлового менеджера.
/// </summary>
public sealed class FileEntry
{
    /// <summary>
    /// Служебная запись «..» — переход в родительский каталог (стиль Total Commander).
    /// Не участвует в выделении и файловых операциях.
    /// </summary>
    public static readonly FileEntry ParentEntry = new()
    {
        FullPath = string.Empty,
        Name = "..",
        IsDirectory = true,
    };

    /// <summary>Полный абсолютный путь к элементу.</summary>
    public required string FullPath { get; init; }

    /// <summary>Имя файла или каталога (без пути).</summary>
    public required string Name { get; init; }

    /// <summary>Признак каталога.</summary>
    public bool IsDirectory { get; init; }

    /// <summary>Является ли запись служебной записью «..».</summary>
    public bool IsParent => ReferenceEquals(this, ParentEntry);

    /// <summary>Размер в байтах; 0 для каталогов.</summary>
    public long Size { get; init; }

    /// <summary>Дата и время последнего изменения.</summary>
    public DateTime Modified { get; init; }

    /// <summary>Атрибуты файловой системы (ReadOnly, Hidden, ...).</summary>
    public FileAttributes Attributes { get; init; }

    /// <summary>Признак скрытого элемента.</summary>
    public bool IsHidden => (Attributes & FileAttributes.Hidden) != 0;

    /// <summary>Признак «только чтение».</summary>
    public bool IsReadOnly => (Attributes & FileAttributes.ReadOnly) != 0;

    /// <summary>
    /// Символ-иконка для отображения в UI (UI-02): глиф по категории типа файла
    /// (каталог, исполняемый файл, архив, картинка, аудио, видео, текст).
    /// </summary>
    public string Icon => FileIconResolver.Glyph(FileIconResolver.Resolve(this));

    /// <summary>Читаемый размер: «1,5 КБ», «2,3 МБ» и т.п. для каталогов — «&lt;DIR&gt;».</summary>
    public string SizeText => IsDirectory
        ? "<DIR>"
        : FormatSize(Size);

    /// <summary>Форматирует количество байтов в человекочитаемый вид.</summary>
    public static string FormatSize(long bytes)
    {
        string[] units = ["Б", "КБ", "МБ", "ГБ", "ТБ", "ПБ"];
        double size = bytes;
        int unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        // Целые значения показываем без дробной части; культура инвариантна для стабильного вывода
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return size >= 10 || unit == 0
            ? string.Format(inv, "{0:0} {1}", size, units[unit])
            : string.Format(inv, "{0:0.0} {1}", size, units[unit]);
    }
}
