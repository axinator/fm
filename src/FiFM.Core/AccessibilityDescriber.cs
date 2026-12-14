namespace FiFM.Core;

/// <summary>
/// Доступность (UI-05, этап 25): текстовые описания элементов и выделения
/// для скринридеров и строки состояния. Чистые функции без зависимостей
/// от UI — тестируемые в ядре; UI использует их для AutomationProperties
/// и озвучивания SelectionChanged.
/// </summary>
public static class AccessibilityDescriber
{
    /// <summary>Формат даты в описаниях (совпадает с форматом столбца «Дата»).</summary>
    private const string DateFormat = ColumnTextResolver.DateFormat;

    /// <summary>
    /// Русская плюрализация: форма существительного для количества n
    /// (правила: 1/21/31… — one; 2–4/22–24… — few; иначе many).
    /// </summary>
    /// <param name="n">Количество (отрицательные treated как 0).</param>
    /// <param name="one">Форма для 1 («элемент»).</param>
    /// <param name="few">Форма для 2–4 («элемента»).</param>
    /// <param name="many">Форма для 5+ («элементов»).</param>
    public static string Pluralize(int n, string one, string few, string many)
    {
        var abs = Math.Abs(n);
        var mod100 = abs % 100;
        var mod10 = abs % 10;
        return mod100 is >= 11 and <= 14 ? many
            : mod10 switch
            {
                1 => one,
                2 or 3 or 4 => few,
                _ => many,
            };
    }

    /// <summary>
    /// Описание элемента для скринридера: тип, имя, размер (для файлов),
    /// дата изменения и признаки (скрытый, только чтение).
    /// Служебная запись «..» описывается как «Родительский каталог».
    /// </summary>
    public static string DescribeEntry(FileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsParent)
            return "Родительский каталог";

        var parts = new List<string>
        {
            entry.IsDirectory ? $"Каталог {entry.Name}" : $"Файл {entry.Name}",
        };

        if (!entry.IsDirectory && entry.Size > 0)
            parts.Add($"размер {entry.SizeText}");

        if (entry.Modified != default)
            parts.Add($"изменён {entry.Modified.ToString(DateFormat)}");

        if (entry.IsHidden)
            parts.Add("скрытый");
        if (entry.IsReadOnly)
            parts.Add("только чтение");

        return string.Join(", ", parts);
    }

    /// <summary>
    /// Описание выделения панели: «Выделено 3 из 12 элементов»,
    /// «Выделение пусто» при нулевом выделении.
    /// </summary>
    /// <param name="selectedCount">Число выделенных элементов.</param>
    /// <param name="totalCount">Всего элементов на панели.</param>
    public static string DescribeSelection(int selectedCount, int totalCount)
    {
        if (selectedCount <= 0)
            return "Выделение пусто";

        var itemWord = Pluralize(selectedCount, "элемент", "элемента", "элементов");
        var totalWord = Pluralize(totalCount, "элемент", "элемента", "элементов");

        // Панель может состоять только из выделенных — тогда пишем без «из N»
        if (selectedCount == totalCount)
            return $"Выделено {selectedCount} {itemWord}";

        return $"Выделено {selectedCount} {itemWord} из {totalCount} {totalWord}";
    }

    /// <summary>
    /// Описание хода длительной операции для скринридера:
    /// «Копирование: 45 процентов, обработано 90 из 200 файлов».
    /// </summary>
    /// <param name="operationName">Название операции («Копирование», «Удаление»…).</param>
    /// <param name="done">Выполнено элементов.</param>
    /// <param name="total">Всего элементов (0 — неизвестно).</param>
    public static string DescribeProgress(string operationName, int done, int total)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);
        if (done < 0) throw new ArgumentOutOfRangeException(nameof(done));
        if (total < 0) throw new ArgumentOutOfRangeException(nameof(total));

        if (total <= 0)
            return $"{operationName}: обработано {done} {Pluralize(done, "элемент", "элемента", "элементов")}";

        var percent = Math.Min(100, done * 100 / total);
        var word = Pluralize(total, "элемент", "элемента", "элементов");
        return $"{operationName}: {percent} процентов, обработано {done} из {total} {word}";
    }
}